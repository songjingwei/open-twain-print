using System.Threading.Channels;
using System.Text.Json;
using Xunit;

namespace OpenTwainPrint.Core.Tests;

public sealed class JobProgressTests : IAsyncLifetime
{
    private readonly string _dataDir = Path.Combine(Path.GetTempPath(), "otp-progress-" + Guid.NewGuid().ToString("N"));
    private JobService _service = null!;
    private CancellationTokenSource _runCts = null!;
    private Task _runTask = Task.CompletedTask;

    public Task InitializeAsync()
    {
        _service = new JobService(_dataDir);
        _runCts = new CancellationTokenSource();
        _runTask = _service.RunAsync(_runCts.Token);
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        _runCts.Cancel();
        try { await _runTask; } catch (OperationCanceledException) { }
        TestDataDirectory.Delete(_dataDir);
    }

    [Fact]
    public async Task ScanJam_KeepsSavedPageProgressOnFailedJob()
    {
        var events = Subscribe();
        var request = JsonSerializer.SerializeToElement(new
        {
            deviceId = "mock-01",
            options = new
            {
                dpi = 150, colorMode = "color", paperSource = "feeder", pageSize = new { name = "A4" },
                format = "jpeg", mockPages = 3, mockFaultPage = 2, mockScenario = "jam",
            },
        });
        var job = _service.Submit("scan", "jam-progress", request, null);
        job = await WaitFor(job.JobId, "scan", "failed");
        Assert.Equal(JobErrorCodes.DevicePaperJam, job.ErrorCode);
        Assert.Equal(1, job.PageCount);
        Assert.NotNull(job.Progress);
        Assert.Equal(JobProgressStages.Scanning, job.Progress.Stage);
        Assert.Equal(1, job.Progress.Current);
        Assert.Null(job.Progress.Total);
        var listed = Assert.Single(_service.List("scan"), j => j.JobId == job.JobId);
        Assert.Equal(job.Progress, listed.Progress);
        Assert.Equal(job.Revision, listed.Revision);
        await AssertRevisions(events, job);
    }

    [Fact]
    public async Task CompletedPrint_KeepsSubmittedProgressOnListAndDetail()
    {
        _service.Changed += _ => throw new InvalidOperationException("Simulated notification failure");
        var events = Subscribe();
        var meta = JsonSerializer.SerializeToElement(new
        {
            deviceId = "mock-01",
            options = new
            {
                paperTray = "tray-1", mediaSize = new { widthMm = 210, heightMm = 297 },
                scaling = "none", offsetMm = new { x = 0, y = 0 }, copies = 1, duplex = false, color = true,
            },
        });
        var job = _service.Submit("print", "print-progress", meta, "%PDF-1.4\n%test\n"u8.ToArray());
        job = await WaitFor(job.JobId, "print", "completed");
        Assert.NotNull(job.Progress);
        Assert.Equal(JobProgressStages.Submitted, job.Progress.Stage);
        Assert.Null(job.Progress.Total);
        var listed = Assert.Single(_service.List("print"), j => j.JobId == job.JobId);
        Assert.Equal(job.Progress, listed.Progress);
        Assert.Equal(job.Revision, listed.Revision);
        await AssertRevisions(events, job);
        Assert.Equal(job, new JobRepository(Path.Combine(_dataDir, "otp.db")).GetJob("print", job.JobId));
    }

    private ChannelReader<JobEvent> Subscribe()
    {
        var channel = Channel.CreateUnbounded<JobEvent>();
        _service.Changed += value => channel.Writer.TryWrite(value);
        return channel.Reader;
    }

    private static async Task AssertRevisions(ChannelReader<JobEvent> events, Job job)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var revisions = new List<long>();
        while (revisions.Count == 0 || revisions[^1] != job.Revision)
        {
            var value = await events.ReadAsync(timeout.Token);
            Assert.Equal(job.JobId, value.JobId);
            revisions.Add(value.Revision);
        }
        Assert.Equal(new long[] { 2, 3, 4 }, revisions);
    }

    private async Task<Job> WaitFor(string jobId, string kind, string status)
    {
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(15);
        Job job;
        do
        {
            job = _service.Get(kind, jobId);
            if (job.Status == status) return job;
            await Task.Delay(25);
        } while (DateTime.UtcNow < deadline);
        return job;
    }
}
