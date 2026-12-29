using System.Diagnostics;
using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace OpenTwainPrint.Core;

public sealed class JobService
{
    private readonly string _dataDirectory;
    private readonly JobRepository _repository;
    private readonly IDeviceProvider _devices;
    private readonly SemaphoreSlim _wake = new(0, 1);
    private readonly object _gate = new();
    private readonly Dictionary<string, ActiveExecution> _activeJobs = new(StringComparer.Ordinal);

    private sealed class ActiveExecution(CancellationTokenSource cancellation)
    {
        public CancellationTokenSource Cancellation { get; } = cancellation;
        public bool HandingOffToPrinter { get; set; }
        public TaskCompletionSource? PauseResume { get; set; }
        public MockDeviceState? Mock { get; set; }
    }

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

    public Job Submit(string kind, string idempotencyKey, JsonElement request, byte[]? pdf, string subject = "",
        Func<DeviceAdapter, bool>? canSeeDevice = null)
    {
        lock (_gate)
        {
            EnsureKind(kind);
            ValidateIdempotencyKey(idempotencyKey);

            var requestHash = RequestCanonicalizer.HashRequest(kind, request, pdf);
            var existing = _repository.FindIdempotency(kind, idempotencyKey, subject);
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

            if (!device.Mock && canSeeDevice?.Invoke(device) == false)
            {
                throw new JobException(404, "device.notFound", "Device was not found.");
            }

            EnsureExecutable(device);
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
            _repository.InsertJobWithIdempotency(insert, subject, idempotencyKey, requestHash);

            var job = _repository.GetJob(kind, jobId)!;
            WakeWorker();
            return job;
        }
    }

    public int CleanupExpiredJobs(TimeSpan retention, DateTimeOffset? now = null)
    {
        lock (_gate)
        {
            var deleted = _repository.CleanupExpiredJobs(retention, now);
            foreach (var jobId in deleted)
            {
                try
                {
                    var jobDir = SafePaths.JobDirectory(_dataDirectory, jobId);
                    if (Directory.Exists(jobDir))
                    {
                        Directory.Delete(jobDir, recursive: true);
                    }
                }
                catch (IOException)
                {
                    // Keep remaining jobs eligible for cleanup.
                }
                catch (UnauthorizedAccessException)
                {
                }
            }

            return deleted.Count;
        }
    }

    public string SubjectOf(string jobId) => _repository.SubjectOf(jobId);

    private void EnsureOwner(string jobId, string subject)
    {
        SafePaths.EnsureSafeId(jobId, "jobId");
        if (SubjectOf(jobId) != subject)
            throw new JobException(404, "job.notFound", "Job was not found.");
    }

    public Job ResumePrint(string jobId, string subject = "")
    {
        Job resumed;
        TaskCompletionSource resumeSignal;
        lock (_gate)
        {
            EnsureOwner(jobId, subject);
            var existing = _repository.GetJob(JobKinds.Print, jobId)
                ?? throw new JobException(404, "job.notFound", "Job was not found.");

            if (!string.Equals(existing.Status, JobStatuses.Paused, StringComparison.Ordinal))
            {
                throw new JobException(409, "job.notResumable", $"Job is in status '{existing.Status}' and cannot be resumed.");
            }

            if (!_activeJobs.TryGetValue(jobId, out var execution) || execution.PauseResume is not { } signal)
            {
                throw new JobException(409, "job.notResumable", "Print job is not actively paused on this worker.");
            }

            if (!_repository.TryResumePausedPrint(jobId, out var job) || job is null)
            {
                throw new JobException(409, "job.notResumable", "Job could not be resumed.");
            }

            resumeSignal = signal;
            execution.PauseResume = null;
            execution.Mock?.Start();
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

    public Job[] List(string kind, string subject = "")
    {
        lock (_gate)
        {
            EnsureKind(kind);
            return _repository.ListJobs(kind, subject);
        }
    }

    public Job Get(string kind, string jobId, string subject = "")
    {
        lock (_gate)
        {
            EnsureKind(kind);
            EnsureOwner(jobId, subject);
            return _repository.GetJob(kind, jobId)
                ?? throw new JobException(404, "job.notFound", "Job was not found.");
        }
    }

    public Job Cancel(string kind, string jobId, string subject = "")
    {
        Job cancelledJob;
        lock (_gate)
        {
            EnsureKind(kind);
            EnsureOwner(jobId, subject);
            if (kind == JobKinds.Print && _activeJobs.TryGetValue(jobId, out var active) && active.HandingOffToPrinter)
                throw new JobException(409, "job.notCancellable", "Check the Windows print queue before cancelling or retrying.");
            if (!_repository.TryCancel(kind, jobId, out var job) || job is null)
            {
                var existing = job ?? _repository.GetJob(kind, jobId)
                    ?? throw new JobException(404, "job.notFound", "Job was not found.");
                throw new JobException(409, "job.notCancellable", $"Job is in status '{existing.Status}' and cannot be cancelled.");
            }

            cancelledJob = job;
            if (_activeJobs.TryGetValue(jobId, out var execution))
            {
                execution.Cancellation.Cancel();
            }
        }

        var eventType = kind == JobKinds.Scan
            ? EventTypes.ScanJobStatusChanged
            : EventTypes.PrintJobStatusChanged;
        RaiseChanged(new JobEvent(eventType, jobId, cancelledJob.Revision));
        return cancelledJob;
    }

    public void DeleteTerminal(string kind, string jobId, string subject = "")
    {
        lock (_gate)
        {
            EnsureKind(kind);
            EnsureOwner(jobId, subject);
            var existing = _repository.GetJob(kind, jobId)
                ?? throw new JobException(404, "job.notFound", "Job was not found.");
            if (existing.Status is not (JobStatuses.Completed or JobStatuses.Cancelled or JobStatuses.Failed))
            {
                throw new JobException(409, "job.notDeletable",
                    $"Job is in status '{existing.Status}' and cannot be deleted.");
            }

            if (!_repository.TryDeleteTerminal(kind, jobId))
            {
                throw new JobException(409, "job.notDeletable",
                    $"Job is in status '{existing.Status}' and cannot be deleted.");
            }

            try
            {
                var jobDir = SafePaths.JobDirectory(_dataDirectory, jobId);
                if (Directory.Exists(jobDir))
                    Directory.Delete(jobDir, recursive: true);
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }

        var eventType = kind == JobKinds.Scan
            ? EventTypes.ScanJobDeleted
            : EventTypes.PrintJobDeleted;
        RaiseChanged(new JobEvent(eventType, jobId, 0));
    }

    public async Task<PrintJobTracking> GetPrintTrackingAsync(
        string jobId, string subject = "", CancellationToken cancellationToken = default)
    {
        Job job;
        PrintJobBinding? binding;
        lock (_gate)
        {
            EnsureOwner(jobId, subject);
            job = _repository.GetJob(JobKinds.Print, jobId)
                ?? throw new JobException(404, "job.notFound", "Job was not found.");
            binding = _repository.GetPrintBinding(jobId);
        }

        NativeJobObservation? live = null;
        if (binding is not null)
        {
            try
            {
                var device = _devices.Find(job.DeviceId);
                if (device?.PrintTracker is { } tracker)
                    live = await tracker.QueryAsync(binding, device, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception)
            {
                live = null;
            }
        }

        lock (_gate)
        {
            if (_repository.GetJob(JobKinds.Print, jobId) is null)
                throw new JobException(404, "job.notFound", "Job was not found.");
            var current = _repository.GetPrintBinding(jobId);
            var snapshot = _repository.GetPrintSnapshot(jobId);
            if (live is not null && current is not null && current == binding &&
                live.Source == current.Source && live.ExternalJobId == current.ExternalJobId &&
                live.Binding == current.Binding)
            {
                var persisted = _repository.TryPersistPrintObservation(jobId, live, current);
                snapshot = _repository.GetPrintSnapshot(jobId);
                if (snapshot is not null && snapshot.Source == current.Source &&
                    snapshot.ExternalJobId == current.ExternalJobId)
                    return ToTracking(jobId, snapshot, live: persisted && live.Live);
            }

            if (snapshot is not null && current is not null &&
                snapshot.Source == current.Source && snapshot.ExternalJobId == current.ExternalJobId)
            {
                var cached = ToTracking(jobId, snapshot, live: false);
                if (PrintTrackingStates.IsTerminal(cached.State)) return cached;
                return cached with { State = PrintTrackingStates.Unknown, Reasons = ["unverified"] };
            }

            return new PrintJobTracking(
                jobId,
                current?.Source ?? PrintJobSources.None,
                current?.ExternalJobId,
                PrintTrackingStates.Unknown,
                current is null ? ["unbound"] : ["unverified"],
                null, null, null, null,
                DateTimeOffset.UtcNow,
                Live: false);
        }
    }

    private void TryStorePrintObservation(string jobId, NativeJobObservation observation)
    {
        try
        {
            var binding = new PrintJobBinding(
                jobId, observation.Source, observation.ExternalJobId, observation.Binding, null, observation.ObservedAt);
            _repository.TryPersistPrintObservation(jobId, observation, writeBinding: binding);
        }
        catch (SqliteException)
        {
            // Tracking must not change print delivery.
        }
    }

    private static PrintJobTracking ToTracking(string jobId, PrintJobSnapshot snapshot, bool live) =>
        new(jobId, snapshot.Source, snapshot.ExternalJobId, snapshot.State, PrintTrackingJson.Reasons(snapshot.ReasonsJson),
            snapshot.ImpressionsCompleted, snapshot.ImpressionsTotal,
            snapshot.SheetsCompleted, snapshot.SheetsTotal, snapshot.ObservedAt, live);

    public Page[] Pages(string jobId, string subject = "")
    {
        lock (_gate)
        {
            EnsureOwner(jobId, subject);
            var job = _repository.GetJobById(jobId)
                ?? throw new JobException(404, "job.notFound", "Job was not found.");
            if (!string.Equals(job.Kind, JobKinds.Scan, StringComparison.Ordinal))
            {
                throw new JobException(404, "page.notFound", "Pages are only available for scan jobs.");
            }

            return _repository.ListPages(jobId);
        }
    }

    public byte[] ReadPage(string jobId, string pageId, string subject = "")
    {
        lock (_gate)
        {
            EnsureOwner(jobId, subject);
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
        using var stopping = CancellationTokenSource.CreateLinkedTokenSource(token);
        var workers = new Dictionary<string, Task>(StringComparer.Ordinal);
        var wake = _wake.WaitAsync(stopping.Token);
        try
        {
            while (!stopping.IsCancellationRequested)
            {
                foreach (var (deviceId, worker) in workers.Where(entry => entry.Value.IsCompleted).ToArray())
                {
                    workers.Remove(deviceId);
                    await worker.ConfigureAwait(false);
                }

                foreach (var deviceId in _repository.ListPendingDeviceIds())
                {
                    if (!workers.ContainsKey(deviceId))
                    {
                        workers.Add(deviceId, Task.Run(() => RunDeviceAsync(deviceId, stopping.Token)));
                    }
                }

                // Reuse the same wait when a device finishes before a submission wakes the dispatcher.
                await Task.WhenAny(workers.Values.Append(wake)).ConfigureAwait(false);
                if (wake.IsCompleted)
                {
                    wake = _wake.WaitAsync(stopping.Token);
                }
            }
        }
        finally
        {
            await stopping.CancelAsync().ConfigureAwait(false);
            await Task.WhenAll(workers.Values).ConfigureAwait(false);
        }
    }

    private async Task RunDeviceAsync(string deviceId, CancellationToken hostToken)
    {
        while (true)
        {
            PendingJob pending;
            ActiveExecution execution;
            lock (_gate)
            {
                if (hostToken.IsCancellationRequested || _repository.ClaimNextPendingJob(deviceId) is not { } next)
                {
                    return;
                }

                pending = next;
                execution = new ActiveExecution(CancellationTokenSource.CreateLinkedTokenSource(hostToken));
                _activeJobs.Add(pending.JobId, execution);
            }

            try
            {
                await ExecuteJobAsync(pending, execution, hostToken).ConfigureAwait(false);
            }
            catch (Exception)
            {
                // Per-job faults are handled inside ExecuteJobAsync.
            }
            finally
            {
                lock (_gate)
                {
                    _activeJobs.Remove(pending.JobId);
                }

                execution.Mock?.Finish();
                execution.Cancellation.Dispose();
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

    private async Task ExecuteJobAsync(PendingJob pending, ActiveExecution execution, CancellationToken hostToken)
    {
        var token = execution.Cancellation.Token;
        if (_repository.GetJobStatus(pending.JobId) != JobStatuses.Running)
        {
            return;
        }

        try
        {
            RaiseJobStatusChanged(pending.Kind, pending.JobId, pending.Revision);

            token.ThrowIfCancellationRequested();
            if (_repository.GetJobStatus(pending.JobId) != JobStatuses.Running)
            {
                return;
            }

            if (pending.Kind == JobKinds.Scan)
            {
                await ExecuteScanAsync(pending, execution, token).ConfigureAwait(false);
            }
            else
            {
                await ExecutePrintAsync(pending, execution, token).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (hostToken.IsCancellationRequested)
        {
            // Startup recovery will handle the interrupted job.
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            // Job cancellation already persisted.
        }
        catch (JobException ex)
        {
            execution.Mock?.Fault(ex.Code);
            ApplyExecutionFault(pending, ex.Code);
        }
        catch (Exception)
        {
            ApplyExecutionFault(pending, null);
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

    private static void EnsureExecutable(DeviceAdapter device)
    {
        if (device.DiscoveryOnly)
        {
            throw new JobException(409, JobErrorCodes.DeviceDiscoveryOnly, "This device is available for discovery only.");
        }
    }

    private async Task ExecuteScanAsync(PendingJob pending, ActiveExecution execution, CancellationToken token)
    {
        var job = _repository.GetJobById(pending.JobId)
            ?? throw new InvalidOperationException("Pending scan job disappeared.");
        var device = _devices.Find(job.DeviceId)
            ?? throw new JobException(409, JobErrorCodes.DeviceOffline, "The scanner is unavailable.");
        EnsureExecutable(device);
        execution.Mock = device.MockState;
        execution.Mock?.Start();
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

            lock (_gate)
            {
                if (!_repository.TryRecordScanPage(pending.JobId, pageId, sequence, out var updated) || updated is null)
                    return;
                RaiseChanged(new JobEvent(EventTypes.ScanPageCompleted, pending.JobId, updated.Revision, pageId, sequence));
            }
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

    private async Task ExecutePrintAsync(PendingJob pending, ActiveExecution execution, CancellationToken token)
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
        EnsureExecutable(device);
        execution.Mock = device.MockState;
        execution.Mock?.Start();
        var printer = device.Printer
            ?? throw new InvalidOperationException("Device printer is not available.");

        using var document = JsonDocument.Parse(pending.RequestJson);
        var request = document.RootElement;

        if (device.IsPrintQueue)
        {
            // Serialize with Cancel so a job cannot be marked cancelled while Windows may print it.
            lock (_gate)
            {
                token.ThrowIfCancellationRequested();
                _activeJobs[pending.JobId].HandingOffToPrinter = true;
            }
        }
        JobProgress? acknowledgement = null;
        string? lastNotifiedStage = null;
        long lastNotification = 0;
        var mockTray = device.Mock && request.TryGetProperty("options", out var options) &&
            options.TryGetProperty("paperTray", out var tray) && tray.ValueKind == JsonValueKind.String ? tray.GetString() : null;
        var progress = new SynchronousProgress(value =>
        {
            // Store the acknowledgement with the terminal transition after the adapter returns.
            if (value.Stage == JobProgressStages.Submitted)
            {
                acknowledgement = value;
                return;
            }
            try
            {
                lock (_gate)
                {
                    if (_repository.UpdatePrintProgress(pending.JobId, value) is not { } revision) return;
                    if (lastNotifiedStage == value.Stage && Stopwatch.GetElapsedTime(lastNotification) < TimeSpan.FromMilliseconds(250))
                        return;
                    lastNotifiedStage = value.Stage;
                    lastNotification = Stopwatch.GetTimestamp();
                    RaiseJobStatusChanged(JobKinds.Print, pending.JobId, revision);
                }
            }
            catch (SqliteException)
            {
                // Progress persistence is best effort and cannot affect the printer handoff.
            }
        });
        var tracking = new PrintExecutionContext(pending.JobId);
        if (printer is ITrackedPrinterAdapter tracked)
        {
            await tracked.PrintAsync(
                request,
                pdfPath,
                errorCode => PausePrintAsync(pending.JobId, errorCode, mockTray, token),
                progress,
                token,
                tracking).ConfigureAwait(false);
        }
        else
        {
            await printer.PrintAsync(
                request,
                pdfPath,
                errorCode => PausePrintAsync(pending.JobId, errorCode, mockTray, token),
                progress,
                token).ConfigureAwait(false);
        }

        if (tracking.Observation is { } observation)
            TryStorePrintObservation(pending.JobId, observation);

        Job? completed;
        try
        {
            var submitted = acknowledgement ?? new JobProgress(JobProgressStages.Submitted, 0, null);
            _repository.TrySetTerminalStatus(pending.JobId, JobStatuses.Completed, null, null, out completed, submitted);
        }
        catch (SqliteException)
        {
            throw new JobException(409, JobErrorCodes.PrintOutcomeUnknown, "Check the queue and printer output before retrying.");
        }
        if (completed is not null)
            RaiseJobStatusChanged(JobKinds.Print, pending.JobId, completed.Revision);
    }

    private async Task PausePrintAsync(string jobId, string errorCode, string? trayId, CancellationToken token)
    {
        TaskCompletionSource pauseResume;
        Job paused;
        lock (_gate)
        {
            token.ThrowIfCancellationRequested();
            if (!_activeJobs.TryGetValue(jobId, out var execution) ||
                !_repository.TryPausePrint(jobId, errorCode, out var job) || job is null)
            {
                throw new OperationCanceledException();
            }

            pauseResume = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            execution.PauseResume = pauseResume;
            execution.Mock?.Pause(errorCode, trayId);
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

    private void RaiseChanged(JobEvent jobEvent)
    {
        if (Changed is not { } listeners) return;
        foreach (Action<JobEvent> listener in listeners.GetInvocationList())
        {
            try { listener(jobEvent); }
            catch (Exception) { /* Notifications do not determine the job outcome. */ }
        }
    }

    private sealed class SynchronousProgress(Action<JobProgress> onReport) : IProgress<JobProgress>
    {
        public void Report(JobProgress value) => onReport(value);
    }
}
