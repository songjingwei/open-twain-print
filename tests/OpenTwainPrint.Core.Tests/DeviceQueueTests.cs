using System.Text.Json;
using Xunit;

namespace OpenTwainPrint.Core.Tests;

public sealed class DeviceQueueTests : IAsyncLifetime
{
    private readonly string _dataDir = Path.Combine(Path.GetTempPath(), "otp-device-queues-" + Guid.NewGuid().ToString("N"));
    private readonly CancellationTokenSource _stop = new();
    private JobService _service = null!;
    private Task _worker = Task.CompletedTask;

    public Task InitializeAsync()
    {
        _service = new JobService(_dataDir);
        _worker = _service.RunAsync(_stop.Token);
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        _stop.Cancel();
        try
        {
            await _worker;
        }
        finally
        {
            _stop.Dispose();
            TestDataDirectory.Delete(_dataDir);
        }
    }

    [Fact]
    public async Task PausedPrint_AllowsOtherDeviceToScan_AndKeepsSameDeviceFifo()
    {
        var first = SubmitPrint("mock-01", "first");
        await WaitForStatus(first, "paused");
        var second = SubmitPrint("mock-01", "second");
        var third = SubmitScan("mock-01", "third");
        var independent = SubmitScan("mock-scanner", "independent");

        var completedScan = await WaitForStatus(independent, "completed");
        Assert.Equal(1, completedScan.PageCount);
        Assert.Equal("paused", Get(first).Status);
        Assert.Equal("accepted", Get(second).Status);
        Assert.Equal("accepted", Get(third).Status);

        Assert.Equal("running", _service.ResumePrint(first.JobId).Status);
        await WaitForStatus(second, "paused");
        Assert.Equal("completed", Get(first).Status);
        Assert.Equal("accepted", Get(third).Status);
        Assert.Equal("cancelled", _service.Cancel(second.Kind, second.JobId).Status);
        await WaitForStatus(third, "completed");
    }

    [Fact]
    public async Task PausedPrints_ResumeAndCancelByJobId()
    {
        var first = SubmitPrint("mock-printer", "first");
        var second = SubmitPrint("mock-01", "second");
        await WaitForStatus(first, "paused");
        await WaitForStatus(second, "paused");
        var queued = SubmitPrint("mock-printer", "queued");
        var next = SubmitScan("mock-01", "next");

        Assert.Equal("cancelled", _service.Cancel(queued.Kind, queued.JobId).Status);
        Assert.Equal("running", _service.ResumePrint(first.JobId).Status);
        await WaitForStatus(first, "completed");
        Assert.Equal("paused", Get(second).Status);
        Assert.Equal("accepted", Get(next).Status);

        Assert.Equal("cancelled", _service.Cancel(second.Kind, second.JobId).Status);
        await WaitForStatus(next, "completed");
        Assert.Equal("cancelled", Get(queued).Status);
    }

    [Fact]
    public async Task Restart_MarksInterruptedJobsAcrossDevicesUnknown()
    {
        var first = SubmitPrint("mock-printer", "first");
        var second = SubmitPrint("mock-01", "second");
        await WaitForStatus(first, "paused");
        await WaitForStatus(second, "paused");
        var queued = SubmitScan("mock-01", "queued");

        _stop.Cancel();
        await _worker.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal("paused", Get(first).Status);
        Assert.Equal("paused", Get(second).Status);
        Assert.Equal("accepted", Get(queued).Status);

        var restarted = new JobService(_dataDir);
        foreach (var print in new[] { first, second })
        {
            var recovered = restarted.Get(print.Kind, print.JobId);
            Assert.Equal("unknown", recovered.Status);
            Assert.Equal(JobErrorCodes.PrintOutcomeUnknown, recovered.ErrorCode);
        }

        Assert.Equal("unknown", restarted.Get(queued.Kind, queued.JobId).Status);
    }

    private Job Get(Job job) => _service.Get(job.Kind, job.JobId);

    private async Task<Job> WaitForStatus(Job job, string status)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        while (!timeout.IsCancellationRequested)
        {
            job = Get(job);
            if (job.Status == status || job.Status is "failed" or "unknown" or "cancelled" or "completed")
            {
                break;
            }

            await Task.Delay(25);
        }

        Assert.Equal(status, job.Status);
        return job;
    }

    private Job SubmitPrint(string deviceId, string key) => _service.Submit("print", key,
        JsonSerializer.SerializeToElement(new
        {
            deviceId,
            options = new
            {
                paperTray = "byPassTray",
                mediaSize = new { widthMm = 210, heightMm = 297 },
                scaling = "none",
                offsetMm = new { x = 0, y = 0 },
                copies = 1,
                duplex = false,
                color = true,
                mockScenario = "outOfPaper",
            },
        }), "%PDF-1.4\n%mock\n"u8.ToArray());

    private Job SubmitScan(string deviceId, string key) => _service.Submit("scan", key,
        JsonSerializer.SerializeToElement(new
        {
            deviceId,
            options = new
            {
                dpi = 150,
                colorMode = "color",
                paperSource = "feeder",
                pageSize = new { name = "A4" },
                format = "jpeg",
                mockPages = 1,
                jpegQuality = 85,
            },
        }), null);
}
