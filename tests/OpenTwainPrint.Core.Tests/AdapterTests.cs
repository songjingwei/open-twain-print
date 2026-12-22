using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using Xunit;

namespace OpenTwainPrint.Core.Tests;

public sealed class AdapterTests : IAsyncLifetime
{
    private readonly string _dataDir = Path.Combine(Path.GetTempPath(), "otp-adapter-tests-" + Guid.NewGuid().ToString("N"));
    private TestDeviceProvider _provider = null!;
    private JobService _service = null!;
    private CancellationTokenSource _runCts = null!;
    private Task _runTask = Task.CompletedTask;

    public Task InitializeAsync()
    {
        _provider = new TestDeviceProvider();
        _service = new JobService(_dataDir, _provider);
        _runCts = new CancellationTokenSource();
        _runTask = _service.RunAsync(_runCts.Token);
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        _runCts.Cancel();
        try
        {
            await _runTask;
        }
        catch (OperationCanceledException)
        {
        }

        if (Directory.Exists(_dataDir))
        {
            Directory.Delete(_dataDir, recursive: true);
        }
    }

    [Fact]
    public void Submit_RoutesToNonMockDeviceByDeviceId()
    {
        var request = Parse(ScanRequest(deviceId: "alt-scanner", pageCount: 1));
        var job = _service.Submit("scan", "route-alt", request, null);
        Assert.Equal("alt-scanner", job.DeviceId);
        Assert.Equal(1, _provider.AltScanner.ValidateCount);
    }

    [Fact]
    public void Submit_MissingDeviceId_Returns400()
    {
        var request = Parse("""{"options":{"pageCount":1}}""");
        var ex = Assert.Throws<JobException>(() => _service.Submit("scan", "no-device", request, null));
        Assert.Equal(400, ex.StatusCode);
    }

    [Fact]
    public async Task Print_ResumeFromChangedHandler_CompletesJob()
    {
        var metadata = Parse(PrintMetadata(deviceId: "alt-printer", testBehavior: "pauseOnce"));
        var pdf = Encoding.UTF8.GetBytes("%PDF-1.4\n%resume-in-changed\n");

        var pausedTcs = new TaskCompletionSource<Job>(TaskCreationOptions.RunContinuationsAsynchronously);
        void OnChanged(JobEvent evt)
        {
            var snapshot = _service.Get("print", evt.JobId);
            if (snapshot.Status != "paused")
            {
                return;
            }

            pausedTcs.TrySetResult(_service.ResumePrint(evt.JobId));
        }

        _service.Changed += OnChanged;
        try
        {
            var job = _service.Submit("print", "resume-changed", metadata, pdf);

            var resumedFromHandler = await pausedTcs.Task.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.Equal("running", resumedFromHandler.Status);
            Assert.Null(resumedFromHandler.ErrorCode);

            var completed = await WaitForStatus("print", job.JobId, "completed", TimeSpan.FromSeconds(10));
            Assert.Equal("completed", completed.Status);
            Assert.Null(completed.ErrorCode);
        }
        finally
        {
            _service.Changed -= OnChanged;
        }
    }

    [Fact]
    public async Task Scan_UnexpectedException_MarksFailed_AndNextJobCompletes()
    {
        var failing = _service.Submit(
            "scan",
            "scan-unexpected",
            Parse(ScanRequest(deviceId: "alt-scanner", pageCount: 2, testBehavior: "unexpected")),
            null);
        var followUp = _service.Submit(
            "scan",
            "scan-after-unexpected",
            Parse(ScanRequest(deviceId: "alt-scanner", pageCount: 1)),
            null);

        failing = await WaitForStatus("scan", failing.JobId, "failed", TimeSpan.FromSeconds(15));
        Assert.Equal("failed", failing.Status);
        Assert.Null(failing.ErrorCode);

        followUp = await WaitForStatus("scan", followUp.JobId, "completed", TimeSpan.FromSeconds(15));
        Assert.Equal(1, followUp.PageCount);
    }

    [Fact]
    public async Task Scan_FailingDevice_DoesNotBlockQueuedJob()
    {
        var failing = _service.Submit(
            "scan",
            "scan-fail",
            Parse(ScanRequest(deviceId: "alt-scanner", pageCount: 3, testBehavior: "offline")),
            null);
        var followUp = _service.Submit(
            "scan",
            "scan-follow",
            Parse(ScanRequest(deviceId: "alt-scanner", pageCount: 1)),
            null);

        failing = await WaitForStatus("scan", failing.JobId, "failed", TimeSpan.FromSeconds(15));
        Assert.Equal("device.offline", failing.ErrorCode);

        followUp = await WaitForStatus("scan", followUp.JobId, "completed", TimeSpan.FromSeconds(15));
        Assert.Equal(1, followUp.PageCount);
    }

    [Fact]
    public async Task Cancel_PausedPrint_ClearsErrorCode()
    {
        var metadata = Parse(PrintMetadata(deviceId: "alt-printer", testBehavior: "pauseForever"));
        var pdf = Encoding.UTF8.GetBytes("%PDF-1.4\n%pause\n");

        var pausedTcs = new TaskCompletionSource<Job>(TaskCreationOptions.RunContinuationsAsynchronously);
        void OnChanged(JobEvent evt)
        {
            var snapshot = _service.Get("print", evt.JobId);
            if (snapshot.Status == "paused")
            {
                pausedTcs.TrySetResult(snapshot);
            }
        }

        _service.Changed += OnChanged;
        try
        {
            var job = _service.Submit("print", "cancel-paused", metadata, pdf);
            job = await pausedTcs.Task.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.Equal(JobErrorCodes.DeviceOutOfPaper, job.ErrorCode);

            var cancelled = _service.Cancel("print", job.JobId);
            Assert.Equal("cancelled", cancelled.Status);
            Assert.Null(cancelled.ErrorCode);
        }
        finally
        {
            _service.Changed -= OnChanged;
        }
    }

    private async Task<Job> WaitForStatus(string kind, string jobId, string status, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            var job = _service.Get(kind, jobId);
            if (job.Status == status)
            {
                return job;
            }

            await Task.Delay(25);
        }

        return _service.Get(kind, jobId);
    }

    private static JsonElement Parse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        return doc.RootElement.Clone();
    }

    private static string ScanRequest(string deviceId, int pageCount, string? testBehavior = null)
    {
        var behaviorJson = testBehavior is null
            ? string.Empty
            : ",\n            \"testBehavior\": \"" + testBehavior + "\"";
        return "{\n" +
            "  \"deviceId\": \"" + deviceId + "\",\n" +
            "  \"options\": {\n" +
            "    \"pageCount\": " + pageCount + behaviorJson + "\n" +
            "  }\n" +
            "}";
    }

    private static string PrintMetadata(string deviceId, string testBehavior) =>
        $$"""
        {
          "deviceId": "{{deviceId}}",
          "options": {
            "testBehavior": "{{testBehavior}}"
          }
        }
        """;

    private sealed class TestDeviceProvider : IDeviceProvider
    {
        public AltScannerAdapter AltScanner { get; } = new();
        private readonly DeviceAdapter _altScannerDevice;
        private readonly DeviceAdapter _altPrinterDevice;

        public TestDeviceProvider()
        {
            var caps = new DeviceCapabilities(
                [150],
                ["color"],
                ["feeder"],
                ["A4"],
                ["jpeg"],
                ["byPassTray"],
                50);
            _altScannerDevice = new DeviceAdapter(
                "alt-scanner",
                "Alt Scanner",
                "online",
                Mock: false,
                caps,
                AltScanner,
                null);
            _altPrinterDevice = new DeviceAdapter(
                "alt-printer",
                "Alt Printer",
                "online",
                Mock: false,
                caps,
                null,
                new AltPrinterAdapter());
        }

        public IReadOnlyList<DeviceAdapter> Discover() => [_altScannerDevice, _altPrinterDevice];

        public DeviceAdapter? Find(string deviceId) =>
            deviceId switch
            {
                "alt-scanner" => _altScannerDevice,
                "alt-printer" => _altPrinterDevice,
                _ => null,
            };
    }

    private sealed class AltScannerAdapter : IScannerAdapter
    {
        public int ValidateCount { get; private set; }

        public void Validate(JsonElement request)
        {
            ValidateCount++;
            if (!request.TryGetProperty("options", out var options) ||
                !options.TryGetProperty("pageCount", out var pageCount) ||
                pageCount.GetInt32() < 1)
            {
                throw new JobException(400, "validation.invalidRequest", "pageCount is required.");
            }
        }

        public async IAsyncEnumerable<byte[]> ScanAsync(
            JsonElement request,
            [EnumeratorCancellation] CancellationToken cancellationToken)
        {
            var options = request.GetProperty("options");
            var pages = options.GetProperty("pageCount").GetInt32();
            var testBehavior = options.TryGetProperty("testBehavior", out var behaviorElement) &&
                               behaviorElement.ValueKind == JsonValueKind.String
                ? behaviorElement.GetString()
                : null;

            for (var page = 1; page <= pages; page++)
            {
                if (page == 1 && testBehavior == "unexpected")
                {
                    throw new InvalidOperationException("Simulated device fault.");
                }

                if (page == 1 && testBehavior == "offline")
                {
                    throw new JobException(409, JobErrorCodes.DeviceOffline, "Alt scanner offline.");
                }

                await Task.Delay(15, cancellationToken).ConfigureAwait(false);
                yield return [0xFF, 0xD8, (byte)page, 0xFF, 0xD9];
            }
        }
    }

    private sealed class AltPrinterAdapter : IPrinterAdapter
    {
        public void Validate(JsonElement request)
        {
            if (!request.TryGetProperty("options", out var options) ||
                !options.TryGetProperty("testBehavior", out var behavior) ||
                behavior.ValueKind != JsonValueKind.String)
            {
                throw new JobException(400, "validation.invalidRequest", "testBehavior is required.");
            }
        }

        public async Task PrintAsync(
            JsonElement request,
            string pdfPath,
            Func<string, Task> pauseAsync,
            CancellationToken cancellationToken)
        {
            _ = pdfPath;
            var testBehavior = request.GetProperty("options").GetProperty("testBehavior").GetString();
            await Task.Delay(10, cancellationToken).ConfigureAwait(false);
            switch (testBehavior)
            {
                case "pauseOnce":
                    await pauseAsync(JobErrorCodes.DeviceOutOfPaper).ConfigureAwait(false);
                    await Task.Delay(10, cancellationToken).ConfigureAwait(false);
                    break;
                case "pauseForever":
                    await pauseAsync(JobErrorCodes.DeviceOutOfPaper).ConfigureAwait(false);
                    await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken).ConfigureAwait(false);
                    break;
            }
        }
    }
}
