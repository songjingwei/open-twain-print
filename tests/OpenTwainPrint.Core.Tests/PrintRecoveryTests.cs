using System.Text;
using System.Text.Json;
using Xunit;

namespace OpenTwainPrint.Core.Tests;

public sealed class PrintRecoveryTests
{
    [Fact]
    public async Task LookupPrint_ResolvesByKeyOrValidates()
    {
        await using var lab = new RecoveryLab();
        var meta = Parse(PrintMetadata());
        var submitted = lab.Service.Submit("print", "lookup-key", meta, SamplePdf());

        var lookedUp = lab.Service.LookupPrint("lookup-key");
        Assert.Equal(submitted.JobId, lookedUp.JobId);

        var missing = Assert.Throws<JobException>(() => lab.Service.LookupPrint("missing-key"));
        Assert.Equal(404, missing.StatusCode);
        Assert.Equal("job.notFound", missing.Code);

        var invalid = Assert.Throws<JobException>(() => lab.Service.LookupPrint(""));
        Assert.Equal(400, invalid.StatusCode);
    }

    [Fact]
    public async Task Print_SameKeyConcurrentAndResubmit_ExecutesOnce()
    {
        await using var lab = new RecoveryLab();
        lab.StartWorker();

        var meta = Parse(PrintMetadata());
        var pdf = SamplePdf();
        const string key = "single-exec-key";

        var tasks = Enumerable.Range(0, 8)
            .Select(_ => Task.Run(() => lab.Service.Submit("print", key, meta, pdf)))
            .ToArray();
        var concurrent = await Task.WhenAll(tasks);
        Assert.All(concurrent, job => Assert.Equal(concurrent[0].JobId, job.JobId));

        var reconciled = lab.Service.Submit("print", key, meta, pdf);
        Assert.Equal(concurrent[0].JobId, reconciled.JobId);

        var completed = await lab.WaitForStatusAsync("print", concurrent[0].JobId, "completed", TimeSpan.FromSeconds(30));
        Assert.Equal("completed", completed.Status);
        Assert.Equal(1, lab.Provider.Printer.ExecutionCount);
    }

    [Fact]
    public async Task Restart_AfterCompletedPrint_LookupAndResubmitDoNotReprint()
    {
        await using var lab = new RecoveryLab();
        lab.StartWorker();

        var meta = Parse(PrintMetadata());
        const string key = "restart-completed";
        var first = lab.Service.Submit("print", key, meta, SamplePdf());
        _ = await lab.WaitForStatusAsync("print", first.JobId, "completed", TimeSpan.FromSeconds(30));
        Assert.Equal(1, lab.Provider.Printer.ExecutionCount);

        await lab.StopWorkerAsync();
        lab.RecreateService();

        var lookedUp = lab.Service.LookupPrint(key);
        Assert.Equal(first.JobId, lookedUp.JobId);
        Assert.Equal("completed", lookedUp.Status);

        var resubmitted = lab.Service.Submit("print", key, meta, SamplePdf());
        Assert.Equal(first.JobId, resubmitted.JobId);
        Assert.Equal(1, lab.Provider.Printer.ExecutionCount);
    }

    [Fact]
    public async Task Restart_AfterPausedPrint_IsUnknown_NotResumable_AndQueueDoesNotReplay()
    {
        await using var lab = new RecoveryLab();
        lab.StartWorker();

        var meta = Parse(PrintMetadata(mockScenario: "outOfPaper"));
        const string key = "pause-restart";
        var job = lab.Service.Submit("print", key, meta, SamplePdf());
        _ = await lab.WaitForStatusAsync("print", job.JobId, "paused", TimeSpan.FromSeconds(30));
        Assert.Equal(1, lab.Provider.Printer.ExecutionCount);

        await lab.StopWorkerAsync();
        lab.RecreateService();

        var recovered = lab.Service.LookupPrint(key);
        Assert.Equal("unknown", recovered.Status);
        Assert.Equal(JobErrorCodes.PrintOutcomeUnknown, recovered.ErrorCode);

        var resumeEx = Assert.Throws<JobException>(() => lab.Service.ResumePrint(job.JobId));
        Assert.Equal("job.notResumable", resumeEx.Code);

        var resubmit = lab.Service.Submit("print", key, meta, SamplePdf());
        Assert.Equal(job.JobId, resubmit.JobId);
        Assert.Equal("unknown", resubmit.Status);
        Assert.Equal(1, lab.Provider.Printer.ExecutionCount);

        lab.StartWorker();
        var barrier = lab.Service.Submit("print", "queue-barrier-print", Parse(PrintMetadata()), SamplePdf());
        _ = await lab.WaitForStatusAsync("print", barrier.JobId, "completed", TimeSpan.FromSeconds(30));

        Assert.Equal("unknown", lab.Service.Get("print", job.JobId).Status);
        Assert.Equal(2, lab.Provider.Printer.ExecutionCount);
    }

    [Fact]
    public async Task Restart_InterruptedScan_KeepsPages_AndQueueDoesNotReplay()
    {
        await using var lab = new RecoveryLab();
        var interrupted = lab.Service.Submit("scan", "interrupted-scan", Parse(ScanRequest(mockPages: 20)), null);

        var firstPage = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void OnChanged(JobEvent evt)
        {
            if (evt.JobId == interrupted.JobId &&
                evt.Type == "scan.pageCompleted" &&
                evt.Sequence == 1)
            {
                firstPage.TrySetResult();
            }
        }

        lab.Service.Changed += OnChanged;
        try
        {
            lab.StartWorker();
            await firstPage.Task.WaitAsync(TimeSpan.FromSeconds(30));
        }
        finally
        {
            lab.Service.Changed -= OnChanged;
        }

        await lab.StopWorkerAsync();
        var pagesBefore = lab.Service.Pages(interrupted.JobId);
        Assert.NotEmpty(pagesBefore);

        lab.RecreateService();
        var recovered = lab.Service.Get("scan", interrupted.JobId);
        Assert.Equal("unknown", recovered.Status);
        Assert.Equal(pagesBefore.Length, recovered.PageCount);
        Assert.Equal(pagesBefore.Select(p => p.PageId), lab.Service.Pages(interrupted.JobId).Select(p => p.PageId));
        Assert.All(lab.Service.Pages(interrupted.JobId), p =>
            Assert.True(lab.Service.ReadPage(interrupted.JobId, p.PageId).Length > 50));

        lab.StartWorker();
        var barrier = lab.Service.Submit("scan", "queue-barrier-scan", Parse(ScanRequest(mockPages: 1)), null);
        _ = await lab.WaitForStatusAsync("scan", barrier.JobId, "completed", TimeSpan.FromSeconds(30));

        var afterBarrier = lab.Service.Get("scan", interrupted.JobId);
        Assert.Equal("unknown", afterBarrier.Status);
        Assert.Equal(recovered.PageCount, afterBarrier.PageCount);
    }

    private static JsonElement Parse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        return doc.RootElement.Clone();
    }

    private static byte[] SamplePdf() => Encoding.UTF8.GetBytes("%PDF-1.4\n%recovery\n");

    private static string PrintMetadata(string mockScenario = "normal")
    {
        var scenario = string.Equals(mockScenario, "normal", StringComparison.Ordinal)
            ? string.Empty
            : ",\"mockScenario\":\"" + mockScenario + "\"";
        return $$"""
        {
          "deviceId": "mock-01",
          "options": {
            "paperTray": "byPassTray",
            "mediaSize": { "widthMm": 210, "heightMm": 297 },
            "scaling": "none",
            "offsetMm": { "x": 0, "y": 0 },
            "copies": 1,
            "duplex": false,
            "color": true{{scenario}}
          }
        }
        """;
    }

    private static string ScanRequest(int mockPages) =>
        $$"""
        {
          "deviceId": "mock-01",
          "options": {
            "dpi": 150,
            "colorMode": "color",
            "paperSource": "feeder",
            "pageSize": { "name": "A4" },
            "format": "jpeg",
            "mockPages": {{mockPages}},
            "jpegQuality": 85
          }
        }
        """;

    private sealed class RecoveryLab : IAsyncDisposable
    {
        public string DataDir { get; } = Path.Combine(Path.GetTempPath(), "otp-recovery-lab-" + Guid.NewGuid().ToString("N"));
        public CountingDeviceProvider Provider { get; }
        public JobService Service { get; private set; }
        private CancellationTokenSource? _runCts;
        private Task _runTask = Task.CompletedTask;

        public RecoveryLab()
        {
            Provider = new CountingDeviceProvider();
            Service = new JobService(DataDir, Provider);
        }

        public void StartWorker()
        {
            if (_runCts is not null)
            {
                throw new InvalidOperationException("Worker is already running; call StopWorkerAsync first.");
            }

            _runCts = new CancellationTokenSource();
            _runTask = Service.RunAsync(_runCts.Token);
        }

        public async Task StopWorkerAsync()
        {
            if (_runCts is null)
            {
                return;
            }

            var cts = _runCts;
            _runCts = null;
            cts.Cancel();
            try
            {
                await _runTask.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
            }
            finally
            {
                cts.Dispose();
                _runTask = Task.CompletedTask;
            }
        }

        public void RecreateService() => Service = new JobService(DataDir, Provider);

        public async Task<Job> WaitForStatusAsync(string kind, string jobId, string status, TimeSpan timeout)
        {
            var deadline = DateTime.UtcNow + timeout;
            while (DateTime.UtcNow < deadline)
            {
                var job = Service.Get(kind, jobId);
                if (job.Status == status)
                {
                    return job;
                }

                await Task.Delay(25).ConfigureAwait(false);
            }

            var last = Service.Get(kind, jobId);
            throw new TimeoutException(
                $"Timed out waiting for job '{jobId}' ({kind}) to reach status '{status}'; last status was '{last.Status}'.");
        }

        public async ValueTask DisposeAsync()
        {
            await StopWorkerAsync().ConfigureAwait(false);
            if (Directory.Exists(DataDir))
            {
                Directory.Delete(DataDir, recursive: true);
            }
        }
    }

    private sealed class CountingDeviceProvider : IDeviceProvider
    {
        public CountingPrinterAdapter Printer { get; } = new();
        private readonly DeviceAdapter _device;

        public CountingDeviceProvider()
        {
            var mock = new MockDeviceProvider().Find(MockDeviceProvider.DefaultDeviceId)!;
            _device = new DeviceAdapter(mock.DeviceId, mock.Name, mock.Status, mock.Mock, mock.Capabilities, mock.Scanner, Printer);
        }

        public IReadOnlyList<DeviceAdapter> Discover() => [_device];

        public DeviceAdapter? Find(string deviceId) =>
            string.Equals(deviceId, MockDeviceProvider.DefaultDeviceId, StringComparison.Ordinal) ? _device : null;
    }

    private sealed class CountingPrinterAdapter : IPrinterAdapter
    {
        private int _executionCount;
        private readonly MockDeviceProvider _mock = new();

        public int ExecutionCount => Interlocked.CompareExchange(ref _executionCount, 0, 0);

        public void Validate(JsonElement request) => _mock.Find(MockDeviceProvider.DefaultDeviceId)!.Printer!.Validate(request);

        public async Task PrintAsync(JsonElement request, string pdfPath, Func<string, Task> pauseAsync, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _executionCount);
            await _mock.Find(MockDeviceProvider.DefaultDeviceId)!.Printer!
                .PrintAsync(request, pdfPath, pauseAsync, cancellationToken).ConfigureAwait(false);
        }
    }
}
