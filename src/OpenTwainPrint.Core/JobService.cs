using System.Text.Json;

namespace OpenTwainPrint.Core;

public sealed class JobService
{
    private const int MockScanPageDelayMs = 220;

    private readonly string _dataDirectory;
    private readonly JobRepository _repository;
    private readonly SemaphoreSlim _wake = new(0);
    private readonly object _gate = new();
    private CancellationTokenSource? _activeExecution;
    private string? _activeJobId;

    public JobService(string dataDirectory)
    {
        if (string.IsNullOrWhiteSpace(dataDirectory))
        {
            throw new ArgumentException("Data directory is required.", nameof(dataDirectory));
        }

        _dataDirectory = dataDirectory;
        Directory.CreateDirectory(_dataDirectory);
        Directory.CreateDirectory(Path.Combine(_dataDirectory, "jobs"));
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

            var requestJson = request.GetRawText();
            string deviceId;
            if (kind == JobKinds.Scan)
            {
                deviceId = RequestValidator.ValidateScan(request).DeviceId;
            }
            else
            {
                deviceId = RequestValidator.ValidatePrint(request, pdf).DeviceId;
            }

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
                    // Keep worker alive; per-job faults are handled inside ExecuteJobAsync where possible.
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
        var linked = CancellationTokenSource.CreateLinkedTokenSource(hostToken);
        lock (_gate)
        {
            _activeJobId = pending.JobId;
            _activeExecution = linked;
        }

        try
        {
            var runningEventType = pending.Kind == JobKinds.Scan
                ? EventTypes.ScanJobStatusChanged
                : EventTypes.PrintJobStatusChanged;
            RaiseChanged(new JobEvent(runningEventType, pending.JobId, pending.Revision));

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
        catch (OperationCanceledException)
        {
            // Cancellation via Cancel() already persisted status; avoid overwriting.
        }
        catch (Exception)
        {
            if (_repository.GetJobStatus(pending.JobId) == JobStatuses.Running)
            {
                if (_repository.TrySetTerminalStatus(pending.JobId, JobStatuses.Failed, null, out var failed) && failed is not null)
                {
                    var eventType = pending.Kind == JobKinds.Scan
                        ? EventTypes.ScanJobStatusChanged
                        : EventTypes.PrintJobStatusChanged;
                    RaiseChanged(new JobEvent(eventType, pending.JobId, failed.Revision));
                }
            }
        }
        finally
        {
            lock (_gate)
            {
                if (string.Equals(_activeJobId, pending.JobId, StringComparison.Ordinal))
                {
                    _activeJobId = null;
                    _activeExecution = null;
                }
            }

            linked.Dispose();
        }
    }

    private async Task ExecuteScanAsync(PendingJob pending, CancellationToken token)
    {
        var request = JsonDocument.Parse(pending.RequestJson).RootElement;
        var validated = RequestValidator.ValidateScan(request);
        var jobDir = Path.Combine(SafePaths.JobDirectory(_dataDirectory, pending.JobId), "pages");
        Directory.CreateDirectory(jobDir);

        for (var sequence = 1; sequence <= validated.MockPages; sequence++)
        {
            if (_repository.GetJobStatus(pending.JobId) != JobStatuses.Running)
            {
                return;
            }

            await Task.Delay(MockScanPageDelayMs, token).ConfigureAwait(false);

            if (_repository.GetJobStatus(pending.JobId) != JobStatuses.Running)
            {
                return;
            }

            var pageId = CreatePageId(pending.JobId, sequence);
            var jpeg = MockScanImageGenerator.CreateJpeg(
                sequence,
                validated.MockPages,
                validated.Dpi,
                validated.ColorMode,
                validated.JpegQuality);
            var pagePath = SafePaths.PageFilePath(_dataDirectory, pending.JobId, pageId);
            await File.WriteAllBytesAsync(pagePath, jpeg, token).ConfigureAwait(false);

            if (!_repository.TryRecordScanPage(pending.JobId, pageId, sequence, out var job) || job is null)
            {
                return;
            }

            RaiseChanged(new JobEvent(EventTypes.ScanPageCompleted, pending.JobId, job.Revision, pageId, sequence));
        }

        if (_repository.TrySetTerminalStatus(pending.JobId, JobStatuses.Completed, validated.MockPages, out var completed) && completed is not null)
        {
            RaiseChanged(new JobEvent(EventTypes.ScanJobStatusChanged, pending.JobId, completed.Revision));
        }
    }

    private async Task ExecutePrintAsync(PendingJob pending, CancellationToken token)
    {
        var pdfPath = SafePaths.PrintPdfPath(_dataDirectory, pending.JobId);
        if (!File.Exists(pdfPath))
        {
            if (_repository.TrySetTerminalStatus(pending.JobId, JobStatuses.Failed, null, out var failed) && failed is not null)
            {
                RaiseChanged(new JobEvent(EventTypes.PrintJobStatusChanged, pending.JobId, failed.Revision));
            }

            return;
        }

        await Task.Delay(30, token).ConfigureAwait(false);

        if (_repository.GetJobStatus(pending.JobId) != JobStatuses.Running)
        {
            return;
        }

        if (_repository.TrySetTerminalStatus(pending.JobId, JobStatuses.Completed, null, out var completed) && completed is not null)
        {
            RaiseChanged(new JobEvent(EventTypes.PrintJobStatusChanged, pending.JobId, completed.Revision));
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
