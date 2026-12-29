using System.Text;
using System.Text.Json;
using Xunit;

namespace OpenTwainPrint.Core.Tests;

public sealed class MockScenarioTests : IAsyncLifetime
{
    private readonly string _dataDir = Path.Combine(Path.GetTempPath(), "otp-mock-scenarios-" + Guid.NewGuid().ToString("N"));
    private JobService _service = null!;
    private readonly MockDeviceProvider _devices = new();
    private readonly DeviceTelemetryQuery _telemetry = new();
    private CancellationTokenSource _runCts = null!;
    private Task _runTask = Task.CompletedTask;

    public Task InitializeAsync()
    {
        _service = new JobService(_dataDir, _devices);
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

        TestDataDirectory.Delete(_dataDir);
    }

    [Fact]
    public void SingleFunctionDevices_RejectWrongKindBeforeStorage()
    {
        var scan = Parse(ScanRequest().Replace("mock-01", MockDeviceProvider.PrinterId));
        var print = Parse(PrintMetadata().Replace("mock-01", MockDeviceProvider.ScannerId));
        Assert.Equal("device.capabilityMismatch", Assert.Throws<JobException>(() =>
            _service.Submit("scan", "wrong-scan", scan, null)).Code);
        Assert.Equal("device.capabilityMismatch", Assert.Throws<JobException>(() =>
            _service.Submit("print", "wrong-print", print, SamplePdf())).Code);
        Assert.Empty(_service.List("scan"));
        Assert.Empty(_service.List("print"));
    }

    [Fact]
    public async Task Scan_Jam_OnFaultPage_KeepsPriorPages()
    {
        var job = _service.Submit("scan", "jam-partial", Parse(ScanRequest(mockPages: 3, mockScenario: "jam", mockFaultPage: 2)), null);
        job = await WaitForTerminal(job.Kind, job.JobId, TimeSpan.FromSeconds(20));

        Assert.Equal("failed", job.Status);
        Assert.Equal(JobErrorCodes.DevicePaperJam, job.ErrorCode);
        Assert.Equal(1, job.PageCount);
        Assert.Single(_service.Pages(job.JobId));
        var live = await _telemetry.QueryAsync(_devices.Find(job.DeviceId)!);
        Assert.Equal("error", live.Status);
        Assert.Contains("media-jam", live.Telemetry.Reasons);
        Assert.Null(live.Telemetry.FeederHasPaper);
    }

    [Fact]
    public async Task Scan_Offline_OnFaultPage_FailsWithPriorPages()
    {
        var job = _service.Submit("scan", "offline-partial", Parse(ScanRequest(mockPages: 3, mockScenario: "offline", mockFaultPage: 1)), null);
        job = await WaitForTerminal(job.Kind, job.JobId, TimeSpan.FromSeconds(20));

        Assert.Equal("failed", job.Status);
        Assert.Equal(JobErrorCodes.DeviceOffline, job.ErrorCode);
        Assert.Equal(0, job.PageCount);
    }

    [Fact]
    public void Scan_Busy_RejectsBeforeJobIsStored()
    {
        var before = _service.List("scan").Length;
        var ex = Assert.Throws<JobException>(() =>
            _service.Submit("scan", "scan-busy", Parse(ScanRequest(mockScenario: "busy")), null));

        Assert.Equal(409, ex.StatusCode);
        Assert.Equal("device.busy", ex.Code);
        Assert.Equal(before, _service.List("scan").Length);
    }

    [Fact]
    public void Print_Busy_RejectsBeforeJobIsStored()
    {
        var before = _service.List("print").Length;
        var ex = Assert.Throws<JobException>(() =>
            _service.Submit("print", "print-busy", Parse(PrintMetadata(mockScenario: "busy")), SamplePdf()));

        Assert.Equal(409, ex.StatusCode);
        Assert.Equal("device.busy", ex.Code);
        Assert.Equal(before, _service.List("print").Length);
    }

    [Fact]
    public async Task Print_Unknown_SameIdempotencyKeyReturnsSameJob()
    {
        var request = Parse(PrintMetadata(mockScenario: "unknown"));
        var first = _service.Submit("print", "unknown-idem", request, SamplePdf());
        first = await WaitForStatus(first.Kind, first.JobId, "unknown", TimeSpan.FromSeconds(15));

        var second = _service.Submit("print", "unknown-idem", request, SamplePdf());
        Assert.Equal(first.JobId, second.JobId);
        Assert.Equal("unknown", second.Status);
        Assert.Equal(JobErrorCodes.PrintOutcomeUnknown, second.ErrorCode);
    }

    [Fact]
    public async Task Print_OutOfPaper_ResumesToCompleted()
    {
        var job = _service.Submit("print", "oop-resume", Parse(PrintMetadata(mockScenario: "outOfPaper")), SamplePdf());
        job = await WaitForStatus(job.Kind, job.JobId, "paused", TimeSpan.FromSeconds(15));
        Assert.Equal(JobErrorCodes.DeviceOutOfPaper, job.ErrorCode);
        Assert.Equal(new JobProgress("submitting", 0, null), job.Progress);
        var live = await _telemetry.QueryAsync(_devices.Find(job.DeviceId)!);
        Assert.Equal("paused", live.Status);
        Assert.Contains("media-empty", live.Telemetry.Reasons);
        Assert.False(Assert.Single(live.Telemetry.Trays, tray => tray.Id == "byPassTray").HasPaper);

        var resumed = _service.ResumePrint(job.JobId);
        Assert.Equal("running", resumed.Status);
        Assert.Null(resumed.ErrorCode);

        job = await WaitForStatus(job.Kind, job.JobId, "completed", TimeSpan.FromSeconds(15));
        Assert.Equal("completed", job.Status);
        Assert.Null(job.ErrorCode);
        Assert.Equal(new JobProgress("submitted", 0, null), job.Progress);
    }

    [Fact]
    public void Scan_Normal_WithMockFaultPage_Rejects()
    {
        var ex = Assert.Throws<JobException>(() =>
            _service.Submit("scan", "normal-fault", Parse(ScanRequest(mockScenario: "normal", mockFaultPage: 1)), null));

        Assert.Equal(400, ex.StatusCode);
    }

    [Fact]
    public void Scan_Busy_WithMockFaultPage_RejectsValidationFirst()
    {
        var ex = Assert.Throws<JobException>(() =>
            _service.Submit("scan", "busy-fault", Parse(ScanRequest(mockScenario: "busy", mockFaultPage: 1)), null));

        Assert.Equal(400, ex.StatusCode);
        Assert.NotEqual("device.busy", ex.Code);
    }

    [Fact]
    public void Print_WithMockPages_Rejects()
    {
        var ex = Assert.Throws<JobException>(() =>
            _service.Submit(
                "print",
                "print-mock-pages",
                Parse(PrintMetadataWithMockPages()),
                SamplePdf()));

        Assert.Equal(400, ex.StatusCode);
    }

    [Fact]
    public void Scan_InvalidMockFaultPage_Rejects()
    {
        var ex = Assert.Throws<JobException>(() =>
            _service.Submit("scan", "bad-fault-page", Parse(ScanRequest(mockPages: 2, mockScenario: "jam", mockFaultPage: 5)), null));

        Assert.Equal(400, ex.StatusCode);
    }

    [Fact]
    public void MockProvider_Capabilities_IncludeBusyScenarios()
    {
        var device = new MockDeviceProvider().Find(MockDeviceProvider.DefaultDeviceId);
        Assert.NotNull(device);
        Assert.Contains("busy", device!.Capabilities.MockScanScenarios!);
        Assert.Contains("busy", device.Capabilities.MockPrintScenarios!);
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

    private async Task<Job> WaitForTerminal(string kind, string jobId, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            var job = _service.Get(kind, jobId);
            if (job.Status is "completed" or "failed" or "unknown" or "cancelled")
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

    private static byte[] SamplePdf() => Encoding.UTF8.GetBytes("%PDF-1.4\n%mock\n");

    private static string ScanRequest(
        int? mockPages = null,
        string mockScenario = "normal",
        int? mockFaultPage = null)
    {
        var extra = new StringBuilder();
        if (mockPages is not null)
        {
            extra.Append(",\"mockPages\":" + mockPages.Value);
        }

        if (!string.Equals(mockScenario, "normal", StringComparison.Ordinal))
        {
            extra.Append(",\"mockScenario\":\"" + mockScenario + "\"");
        }

        if (mockFaultPage is not null)
        {
            extra.Append(",\"mockFaultPage\":" + mockFaultPage.Value);
        }

        return $$"""
        {
          "deviceId": "mock-01",
          "options": {
            "dpi": 150,
            "colorMode": "color",
            "paperSource": "feeder",
            "pageSize": { "name": "A4" },
            "format": "jpeg",
            "jpegQuality": 85{{extra}}
          }
        }
        """;
    }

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

    private static string PrintMetadataWithMockPages() =>
        """
        {
          "deviceId": "mock-01",
          "options": {
            "paperTray": "byPassTray",
            "mediaSize": { "widthMm": 210, "heightMm": 297 },
            "scaling": "none",
            "offsetMm": { "x": 0, "y": 0 },
            "copies": 1,
            "duplex": false,
            "color": true,
            "mockPages": 3
          }
        }
        """;
}


