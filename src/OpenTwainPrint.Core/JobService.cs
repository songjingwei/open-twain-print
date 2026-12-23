using System.Text.Json;

namespace OpenTwainPrint.Core;

public sealed class JobService
{
    private readonly string _dataDirectory;
    private readonly JobRepository _repository;
    private readonly IDeviceProvider _devices;
    private readonly SemaphoreSlim _wake = new(0);
    private readonly object _gate = new();
    private CancellationTokenSource? _activeExecution;
    private string? _activeJobId;
    private TaskCompletionSource? _activePauseResume;

    public JobService(string dataDirectory, IDeviceProvider? devices = null)
    {
        if (string.IsNullOrWhiteSpace(dataDirectory))
        {
            throw new ArgumentException("Data directory is required.", nameof(dataDirectory));
        }

        _dataDirectory = dataDirectory;
        Directory.CreateDirectory(_dataDirectory);
        Directory.CreateDirectory(Path.Combine(_dataDirectory, "jobs"));
        _devices = devices ?? new MockDeviceProvider();
        _repository = new JobRepository(SafePaths.DatabasePath(_dataDirectory));
        PerformStartupRecovery();
    }

    public event Action<JobEvent>? Changed;

    public Job Submit(string kind, string idempotencyKey, JsonElement request, byte[]? pdf)
    {
        lock (_gate)
        {
            EnsureKind(kind);
            ValidateIdempotencyKey(idempotencyKey);

            var requestHash = RequestCanonicalizer.HashRequest(kind, request, pdf);
            var existing = _repository.FindIdempotency(kind, idempotencyKey);
            if (existing is not null)
            {
                if (!string.Equals(existing.RequestHash, requestHash, StringComparison.Ordinal))
                {
                    throw new JobException(409, "idempotency.conflict", "Idempotency key was already used with a different request.");
                }

                var prior = _repository.GetJobById(existing.JobId);
                if (prior is null)
                {
                    throw new JobException(500, "storage.corrupt", "Idempotency record references a missing job.");
                }

                return prior;
            }

            if (kind == JobKinds.Print)
            {
                ValidatePdfPayload(pdf);
            }

            var deviceId = ResolveDeviceId(request);
            var device = _devices.Find(deviceId)
                ?? throw new JobException(404, "device.notFound", "Device was not found.");

            if (kind == JobKinds.Scan)
            {
                if (device.Scanner is null)
                {
                    throw new JobException(400, "device.capabilityMismatch", "Device does not support scanning.");
                }

                device.Scanner.Validate(request);
            }
            else
            {
                if (device.Printer is null)
                {
                    throw new JobException(400, "device.capabilityMismatch", "Device does not support printing.");
                }

                device.Printer.Validate(request);
            }

            var requestJson = request.GetRawText();
            var jobId = CreateJobId(kind);
            var createdAt = DateTimeOffset.UtcNow;
            var jobDir = SafePaths.JobDirectory(_dataDirectory, jobId);
            Directory.CreateDirectory(jobDir);

            if (kind == JobKinds.Print)
            {
                var pdfPath = SafePaths.PrintPdfPath(_dataDirectory, jobId);
                File.WriteAllBytes(pdfPath, pdf!);
            }
            else
            {
                Directory.CreateDirectory(Path.Combine(jobDir, "pages"));
            }

            File.WriteAllText(Path.Combine(jobDir, "request.json"), requestJson);

            var insert = new JobInsert(
                JobId: jobId,
                Kind: kind,
                DeviceId: deviceId,
                Status: JobStatuses.Accepted,
                Revision: 1,
                PageCount: 0,
                CreatedAt: createdAt,
                RequestJson: requestJson,
                PendingExecution: true);
            _repository.InsertJobWithIdempotency(insert, kind, idempotencyKey, requestHash);

            var job = _repository.GetJob(kind, jobId)!;
            WakeWorker();
            return job;
        }
    }

    public Job ResumePrint(string jobId)
    {
        Job resumed;
        TaskCompletionSource resumeSignal;
        lock (_gate)
        {
            SafePaths.EnsureSafeId(jobId, "jobId");
            var existing = _repository.GetJob(JobKinds.Print, jobId)
                ?? throw new JobException(404, "job.notFound", "Job was not found.");

            if (!string.Equals(existing.Status, JobStatuses.Paused, StringComparison.Ordinal))
            {
                throw new JobException(409, "job.notResumable", $"Job is in status '{existing.Status}' and cannot be resumed.");
            }

            if (!string.Equals(_activeJobId, jobId, StringComparison.Ordinal) || _activePauseResume is null)
            {
                throw new JobException(409, "job.notResumable", "Print job is not actively paused on this worker.");
            }

            resumeSignal = _activePauseResume;

            if (!_repository.TryResumePausedPrint(jobId, out var job) || job is null)
            {
                throw new JobException(409, "job.notResumable", "Job could not be resumed.");
            }

            resumed = job;
        }

        try
        {
            RaiseChanged(new JobEvent(EventTypes.PrintJobStatusChanged, jobId, resumed.Revision));
            return resumed;
        }
        finally
        {
            resumeSignal.TrySetResult();
        }
    }

    public Job[] List(string kind)
    {
        lock (_gate)
        {
            EnsureKind(kind);
            return _repository.ListJobs(kind);
        }
    }

    public Job Get(string kind, string jobId)
    {
        lock (_gate)
        {
            EnsureKind(kind);
            SafePaths.EnsureSafeId(jobId, "jobId");
            return _repository.GetJob(kind, jobId)
                ?? throw new JobException(404, "job.notFound", "Job was not found.");
        }
    }

    public Job LookupPrint(string idempotencyKey)
    {
        lock (_gate)
        {
            ValidateIdempotencyKey(idempotencyKey);
            var existing = _repository.FindIdempotency(JobKinds.Print, idempotencyKey);
            if (existing is null)
            {
                throw new JobException(404, "job.notFound", "Job was not found.");
            }

            return _repository.GetJob(JobKinds.Print, existing.JobId)
                ?? throw new JobException(500, "storage.corrupt", "Idempotency record references a missing job.");
        }
    }

    public Job Cancel(string kind, string jobId)
    {
        Job cancelledJob;
        lock (_gate)
        {
            EnsureKind(kind);
            SafePaths.EnsureSafeId(jobId, "jobId");
            if (!_repository.TryCancel(kind, jobId, out var job) || job is null)
            {
                var existing = job ?? _repository.GetJob(kind, jobId)
                    ?? throw new JobException(404, "job.notFound", "Job was not found.");
                throw new JobException(409, "job.notCancellable", $"Job is in status '{existing.Status}' and cannot be cancelled.");
            }

            cancelledJob = job;
            if (string.Equals(_activeJobId, jobId, StringComparison.Ordinal))
            {
                _activeExecution?.Cancel();
                _activePauseResume?.TrySetCanceled();
            }
        }

        var eventType = kind == JobKinds.Scan
            ? EventTypes.ScanJobStatusChanged
            : EventTypes.PrintJobStatusChanged;
        RaiseChanged(new JobEvent(eventType, jobId, cancelledJob.Revision));
        return cancelledJob;
    }

    public Page[] Pages(string jobId)
    {
        lock (_gate)
        {
            SafePaths.EnsureSafeId(jobId, "jobId");
            var job = _repository.GetJobById(jobId)
                ?? throw new JobException(404, "job.notFound", "Job was not found.");
            if (!string.Equals(job.Kind, JobKinds.Scan, StringComparison.Ordinal))
            {
                throw new JobException(404, "page.notFound", "Pages are only available for scan jobs.");
            }

            return _repository.ListPages(jobId);
        }
    }

    public byte[] ReadPage(string jobId, string pageId)
    {
        lock (_gate)
        {
            SafePaths.EnsureSafeId(jobId, "jobId");
            var job = _repository.GetJobById(jobId)
                ?? throw new JobException(404, "job.notFound", "Job was not found.");
            if (!string.Equals(job.Kind, JobKinds.Scan, StringComparison.Ordinal))
            {
                throw new JobException(404, "page.notFound", "Pages are only available for scan jobs.");
            }

            var pages = _repository.ListPages(jobId);
            if (pages.All(page => page.PageId != pageId))
            {
                throw new JobException(404, "page.notFound", "Page was not found.");
            }

            var path = SafePaths.PageFilePath(_dataDirectory, jobId, pageId);
            if (!File.Exists(path))
            {
                throw new JobException(404, "page.notFound", "Page file is not available.");
            }

            return File.ReadAllBytes(path);
        }
    }

    public async Task RunAsync(CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            try
            {
                if (!await _wake.WaitAsync(TimeSpan.FromSeconds(1), token).ConfigureAwait(false))
                {
                    continue;
                }
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                break;
            }

            while (!token.IsCancellationRequested)
            {
                PendingJob? pending;
                lock (_gate)
                {
                    pending = _repository.ClaimNextPendingJob();
                }

                if (pending is null)
                {
                    break;
                }

                try
                {
                    await ExecuteJobAsync(pending, token).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception)
                {
                    // Per-job faults are handled inside ExecuteJobAsync.
                }
            }
        }
    }

    private void PerformStartupRecovery()
    {
        foreach (var jobEvent in _repository.MarkInterruptedJobsUnknown())
        {
            RaiseChanged(jobEvent);
        }
    }

    private async Task ExecuteJobAsync(PendingJob pending, CancellationToken hostToken)
    {
        if (_repository.GetJobStatus(pending.JobId) != JobStatuses.Running)
        {
            return;
        }

        var linked = CancellationTokenSource.CreateLinkedTokenSource(hostToken);
        lock (_gate)
        {
            _activeJobId = pending.JobId;
            _activeExecution = linked;
            _activePauseResume = null;
        }

        try
        {
            var runningEventType = pending.Kind == JobKinds.Scan
                ? EventTypes.ScanJobStatusChanged
                : EventTypes.PrintJobStatusChanged;
            RaiseChanged(new JobEvent(runningEventType, pending.JobId, pending.Revision));

            if (_repository.GetJobStatus(pending.JobId) != JobStatuses.Running)
            {
                return;
            }

            if (pending.Kind == JobKinds.Scan)
            {
                await ExecuteScanAsync(pending, linked.Token).ConfigureAwait(false);
            }
            else
            {
                await ExecutePrintAsync(pending, linked.Token).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (hostToken.IsCancellationRequested)
        {
            // Host shutdown; do not touch job status.
        }
        catch (OperationCanceledException) when (linked.Token.IsCancellationRequested)
        {
            // Job cancellation already persisted.
        }
        catch (JobException ex)
        {
            ApplyExecutionFault(pending, ex.Code);
        }
        catch (Exception)
        {
            ApplyExecutionFault(pending, null);
        }
        finally
        {
            lock (_gate)
            {
                if (string.Equals(_activeJobId, pending.JobId, StringComparison.Ordinal))
                {
                    _activeJobId = null;
                    _activeExecution = null;
                    _activePauseResume = null;
                }
            }

            linked.Dispose();
        }
    }

    private void ApplyExecutionFault(PendingJob pending, string? errorCode)
    {
        if (_repository.GetJobStatus(pending.JobId) != JobStatuses.Running)
        {
            return;
        }

        var unknown = string.Equals(pending.Kind, JobKinds.Print, StringComparison.Ordinal) &&
                      string.Equals(errorCode, JobErrorCodes.PrintOutcomeUnknown, StringComparison.Ordinal);
        var terminalStatus = unknown ? JobStatuses.Unknown : JobStatuses.Failed;
        if (_repository.TrySetTerminalStatus(pending.JobId, terminalStatus, null, errorCode, out var job) && job is not null)
        {
            RaiseJobStatusChanged(pending.Kind, pending.JobId, job.Revision);
        }
    }

    private void RaiseJobStatusChanged(string kind, string jobId, long revision)
    {
        var eventType = kind == JobKinds.Scan
            ? EventTypes.ScanJobStatusChanged
            : EventTypes.PrintJobStatusChanged;
        RaiseChanged(new JobEvent(eventType, jobId, revision));
    }

    private async Task ExecuteScanAsync(PendingJob pending, CancellationToken token)
    {
        var job = _repository.GetJobById(pending.JobId)
            ?? throw new InvalidOperationException("Pending scan job disappeared.");
        var device = _devices.Find(job.DeviceId)
            ?? throw new InvalidOperationException("Scan device disappeared.");
        var scanner = device.Scanner
            ?? throw new InvalidOperationException("Device scanner is not available.");

        var jobDir = Path.Combine(SafePaths.JobDirectory(_dataDirectory, pending.JobId), "pages");
        Directory.CreateDirectory(jobDir);
        var sequence = 0;

        using var document = JsonDocument.Parse(pending.RequestJson);
        var request = document.RootElement;

        await foreach (var jpeg in scanner.ScanAsync(request, token).ConfigureAwait(false))
        {
            if (_repository.GetJobStatus(pending.JobId) != JobStatuses.Running)
            {
                return;
            }

            sequence++;
            var pageId = CreatePageId(pending.JobId, sequence);
            var pagePath = SafePaths.PageFilePath(_dataDirectory, pending.JobId, pageId);
            await File.WriteAllBytesAsync(pagePath, jpeg, token).ConfigureAwait(false);

            if (!_repository.TryRecordScanPage(pending.JobId, pageId, sequence, out var updated) || updated is null)
            {
                return;
            }

            RaiseChanged(new JobEvent(EventTypes.ScanPageCompleted, pending.JobId, updated.Revision, pageId, sequence));
        }

        if (_repository.GetJobStatus(pending.JobId) != JobStatuses.Running)
        {
            return;
        }

        if (_repository.TrySetTerminalStatus(pending.JobId, JobStatuses.Completed, sequence, null, out var completed) && completed is not null)
        {
            RaiseChanged(new JobEvent(EventTypes.ScanJobStatusChanged, pending.JobId, completed.Revision));
        }
    }

    private async Task ExecutePrintAsync(PendingJob pending, CancellationToken token)
    {
        var pdfPath = SafePaths.PrintPdfPath(_dataDirectory, pending.JobId);
        if (!File.Exists(pdfPath))
        {
            if (_repository.TrySetTerminalStatus(pending.JobId, JobStatuses.Failed, null, null, out var failed) && failed is not null)
            {
                RaiseChanged(new JobEvent(EventTypes.PrintJobStatusChanged, pending.JobId, failed.Revision));
            }

            return;
        }

        var job = _repository.GetJobById(pending.JobId)
            ?? throw new InvalidOperationException("Pending print job disappeared.");
        var device = _devices.Find(job.DeviceId)
            ?? throw new InvalidOperationException("Print device disappeared.");
        var printer = device.Printer
            ?? throw new InvalidOperationException("Device printer is not available.");

        using var document = JsonDocument.Parse(pending.RequestJson);
        var request = document.RootElement;

        await printer.PrintAsync(
            request,
            pdfPath,
            errorCode => PausePrintAsync(pending.JobId, errorCode, token),
            token).ConfigureAwait(false);

        if (_repository.GetJobStatus(pending.JobId) != JobStatuses.Running)
        {
            return;
        }

        if (_repository.TrySetTerminalStatus(pending.JobId, JobStatuses.Completed, null, null, out var completed) && completed is not null)
        {
            RaiseChanged(new JobEvent(EventTypes.PrintJobStatusChanged, pending.JobId, completed.Revision));
        }
    }

    private async Task PausePrintAsync(string jobId, string errorCode, CancellationToken token)
    {
        TaskCompletionSource pauseResume;
        Job paused;
        lock (_gate)
        {
            if (_repository.GetJobStatus(jobId) != JobStatuses.Running)
            {
                throw new OperationCanceledException();
            }

            pauseResume = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            _activePauseResume = pauseResume;

            if (!_repository.TryPausePrint(jobId, errorCode, out var job) || job is null)
            {
                _activePauseResume = null;
                throw new OperationCanceledException();
            }

            paused = job;
        }

        RaiseChanged(new JobEvent(EventTypes.PrintJobStatusChanged, jobId, paused.Revision));
        await pauseResume.Task.WaitAsync(token).ConfigureAwait(false);

        if (_repository.GetJobStatus(jobId) != JobStatuses.Running)
        {
            throw new OperationCanceledException();
        }
    }

    private void WakeWorker()
    {
        try
        {
            _wake.Release();
        }
        catch (SemaphoreFullException)
        {
            // Worker is already scheduled.
        }
    }

    private static void ValidatePdfPayload(byte[]? pdf)
    {
        if (pdf is null or { Length: 0 })
        {
            throw new JobException(400, "validation.invalidRequest", "Print jobs require a PDF payload.");
        }

        if (pdf.Length < 5 || pdf[0] != (byte)'%' || pdf[1] != (byte)'P' || pdf[2] != (byte)'D' || pdf[3] != (byte)'F')
        {
            throw new JobException(400, "validation.invalidRequest", "PDF payload is not a valid PDF document.");
        }
    }

    private static string ResolveDeviceId(JsonElement request)
    {
        if (request.ValueKind != JsonValueKind.Object ||
            !request.TryGetProperty("deviceId", out var value) ||
            value.ValueKind != JsonValueKind.String)
        {
            throw new JobException(400, "validation.invalidRequest", "deviceId is required.");
        }

        var deviceId = value.GetString();
        if (string.IsNullOrWhiteSpace(deviceId))
        {
            throw new JobException(400, "validation.invalidRequest", "deviceId must not be empty.");
        }

        return deviceId;
    }

    private static void EnsureKind(string kind)
    {
        if (!JobKinds.IsKnown(kind))
        {
            throw new JobException(400, "validation.invalidRequest", "kind must be scan or print.");
        }
    }

    private static void ValidateIdempotencyKey(string idempotencyKey)
    {
        if (string.IsNullOrWhiteSpace(idempotencyKey))
        {
            throw new JobException(400, "validation.invalidRequest", "Idempotency key is required.");
        }

        if (idempotencyKey.Length > 200)
        {
            throw new JobException(400, "validation.invalidRequest", "Idempotency key is too long.");
        }

        if (idempotencyKey.Contains('/') || idempotencyKey.Contains('\\'))
        {
            throw new JobException(400, "validation.invalidRequest", "Idempotency key contains invalid characters.");
        }
    }

    private static string CreateJobId(string kind) => $"{kind}-{Guid.NewGuid():N}";

    private static string CreatePageId(string jobId, int sequence) => $"{jobId}-page-{sequence:D4}";

    private void RaiseChanged(JobEvent jobEvent) => Changed?.Invoke(jobEvent);
}
