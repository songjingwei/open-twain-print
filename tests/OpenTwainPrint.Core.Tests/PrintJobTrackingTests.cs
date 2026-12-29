using System.Text.Json;
using Xunit;

namespace OpenTwainPrint.Core.Tests;

public sealed class PrintJobTrackingTests : IAsyncLifetime
{
    private readonly string _dataDir = Path.Combine(Path.GetTempPath(), "otp-track-" + Guid.NewGuid().ToString("N"));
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

    [Theory]
    [InlineData(WindowsJobStatusMap.StatusPrinting, PrintTrackingStates.Processing)]
    [InlineData(WindowsJobStatusMap.StatusSpooling, PrintTrackingStates.Processing)]
    [InlineData(WindowsJobStatusMap.StatusPaused, PrintTrackingStates.Stopped)]
    [InlineData(WindowsJobStatusMap.StatusError, PrintTrackingStates.Stopped)]
    [InlineData(WindowsJobStatusMap.StatusPaperout | WindowsJobStatusMap.StatusError, PrintTrackingStates.Stopped)]
    [InlineData(WindowsJobStatusMap.StatusPrinted, PrintTrackingStates.Unknown)]
    [InlineData(WindowsJobStatusMap.StatusComplete, PrintTrackingStates.Unknown)]
    [InlineData(WindowsJobStatusMap.StatusPrinted | WindowsJobStatusMap.StatusComplete, PrintTrackingStates.Unknown)]
    [InlineData(WindowsJobStatusMap.StatusDeleting, PrintTrackingStates.Unknown)]
    [InlineData(WindowsJobStatusMap.StatusDeleted, PrintTrackingStates.Unknown)]
    [InlineData(WindowsJobStatusMap.StatusDeleted | WindowsJobStatusMap.StatusPrinted, PrintTrackingStates.Unknown)]
    public void WindowsSpoolerFlags_NeverTreatQueueReleaseAsPrintedOutput(int status, string state)
    {
        var mapped = WindowsJobStatusMap.Map(status);
        Assert.Equal(state, mapped.State);
        Assert.NotEqual(PrintTrackingStates.Completed, mapped.State);
        Assert.NotEqual(PrintTrackingStates.Aborted, mapped.State);
        Assert.NotEqual(PrintTrackingStates.Cancelled, mapped.State);
        if ((status & WindowsJobStatusMap.StatusPrinted) != 0)
            Assert.Contains("spooled-complete", mapped.Reasons);
        if ((status & WindowsJobStatusMap.StatusComplete) != 0)
            Assert.Contains("queue-complete", mapped.Reasons);
        if ((status & WindowsJobStatusMap.StatusError) != 0)
            Assert.Contains("error", mapped.Reasons);
    }

    [Theory]
    [InlineData(IppJobStatusMap.Pending, PrintTrackingStates.Pending)]
    [InlineData(IppJobStatusMap.Processing, PrintTrackingStates.Processing)]
    [InlineData(IppJobStatusMap.ProcessingStopped, PrintTrackingStates.Stopped)]
    [InlineData(IppJobStatusMap.Canceled, PrintTrackingStates.Cancelled)]
    [InlineData(IppJobStatusMap.Aborted, PrintTrackingStates.Aborted)]
    [InlineData(IppJobStatusMap.Completed, PrintTrackingStates.Completed)]
    [InlineData(0, PrintTrackingStates.Unknown)]
    public void IppJobState_MapsRfc8011(int code, string state) =>
        Assert.Equal(state, IppJobStatusMap.Map(code));

    [Fact]
    public void ParseLpJobId_ReadsRequestIdOnly()
    {
        Assert.Equal("Canon_MFP-42", PrintJobIdentity.ParseLpJobId("request id is Canon_MFP-42 (1 file(s))\n"));
        Assert.Null(PrintJobIdentity.ParseLpJobId("lp: The printer is not responding.\n"));
        Assert.True(PrintJobIdentity.MatchesDocument("OTP-print-abc", "print-abc"));
        Assert.False(PrintJobIdentity.MatchesDocument("document.pdf", "print-abc"));
    }

    [Fact]
    public async Task MockPrint_PersistsBoundCompletedTracking_And404AfterDelete()
    {
        var meta = JsonSerializer.SerializeToElement(new
        {
            deviceId = "mock-printer",
            options = new
            {
                paperTray = "tray-1", mediaSize = new { widthMm = 210, heightMm = 297 },
                scaling = "none", offsetMm = new { x = 0, y = 0 }, copies = 1, duplex = false, color = true,
            },
        });
        var a = _service.Submit("print", "track-a", meta, "%PDF-1.4\n%a\n"u8.ToArray());
        var b = _service.Submit("print", "track-b", meta, "%PDF-1.4\n%b\n"u8.ToArray());
        a = await Wait("print", a.JobId, "completed");
        b = await Wait("print", b.JobId, "completed");
        var first = await _service.GetPrintTrackingAsync(a.JobId);
        var second = await _service.GetPrintTrackingAsync(b.JobId);
        Assert.Equal("mock", first.Source);
        Assert.Equal("completed", first.State);
        Assert.False(string.IsNullOrEmpty(first.ExternalJobId));
        Assert.NotEqual(first.ExternalJobId, second.ExternalJobId);
        Assert.Equal(a.JobId, first.JobId);

        var restarted = new JobService(_dataDir);
        var afterRestart = await restarted.GetPrintTrackingAsync(a.JobId);
        Assert.Equal(first.ExternalJobId, afterRestart.ExternalJobId);
        Assert.Equal("completed", afterRestart.State);
        Assert.False(afterRestart.Live);

        _service.DeleteTerminal("print", b.JobId);
        var missing = await Assert.ThrowsAsync<JobException>(() => _service.GetPrintTrackingAsync(b.JobId));
        Assert.Equal(404, missing.StatusCode);

        var scan = _service.Submit("scan", "scan-track", JsonSerializer.SerializeToElement(new
        {
            deviceId = "mock-scanner",
            options = new { dpi = 150, colorMode = "color", paperSource = "feeder", pageSize = new { name = "A4" }, format = "jpeg", mockPages = 1 },
        }), null);
        await Wait("scan", scan.JobId, "completed");
        var scanTrack = await Assert.ThrowsAsync<JobException>(() => _service.GetPrintTrackingAsync(scan.JobId));
        Assert.Equal(404, scanTrack.StatusCode);

        var unknown = _service.Submit("print", "track-unknown", JsonSerializer.SerializeToElement(new
        {
            deviceId = "mock-printer",
            options = new
            {
                paperTray = "tray-1", mediaSize = new { widthMm = 210, heightMm = 297 },
                scaling = "none", offsetMm = new { x = 0, y = 0 }, copies = 1, duplex = false, color = true,
                mockScenario = "unknown",
            },
        }), "%PDF-1.4\n%u\n"u8.ToArray());
        unknown = await Wait("print", unknown.JobId, "unknown");
        var snapshot = await _service.GetPrintTrackingAsync(unknown.JobId);
        Assert.True(snapshot.State is "unknown" or "unavailable");
        Assert.NotEqual("completed", snapshot.State);
    }

    [Fact]
    public async Task Persist_RejectsStaleAndNonTerminalOverwrite()
    {
        var meta = JsonSerializer.SerializeToElement(new
        {
            deviceId = "mock-printer",
            options = new
            {
                paperTray = "tray-1", mediaSize = new { widthMm = 210, heightMm = 297 },
                scaling = "none", offsetMm = new { x = 0, y = 0 }, copies = 1, duplex = false, color = true,
            },
        });
        var job = _service.Submit("print", "track-stale", meta, "%PDF-1.4\n%s\n"u8.ToArray());
        await Wait("print", job.JobId, "completed");
        var repository = new JobRepository(Path.Combine(_dataDir, "otp.db"));
        var binding = repository.GetPrintBinding(job.JobId)!;
        var stored = repository.GetPrintSnapshot(job.JobId)!;
        Assert.Equal(PrintTrackingStates.Completed, stored.State);
        var older = new NativeJobObservation(
            stored.Source, stored.ExternalJobId!, binding.Binding, PrintTrackingStates.Processing, [],
            null, null, null, null, stored.ObservedAt.AddSeconds(-5), true);
        Assert.False(repository.TryPersistPrintObservation(job.JobId, older, binding));
        Assert.Equal(PrintTrackingStates.Completed, repository.GetPrintSnapshot(job.JobId)!.State);
        var laterNonTerminal = older with
        {
            ObservedAt = stored.ObservedAt.AddSeconds(5),
            State = PrintTrackingStates.Processing,
        };
        Assert.False(repository.TryPersistPrintObservation(job.JobId, laterNonTerminal, binding));
        Assert.Equal(PrintTrackingStates.Completed, repository.GetPrintSnapshot(job.JobId)!.State);
    }

    [Fact]
    public async Task MockJobIdsRemainDistinctAcrossRestart()
    {
        var meta = JsonSerializer.SerializeToElement(new
        {
            deviceId = "mock-printer",
            options = new
            {
                paperTray = "tray-1", mediaSize = new { widthMm = 210, heightMm = 297 },
                scaling = "none", offsetMm = new { x = 0, y = 0 }, copies = 1, duplex = false, color = true,
            },
        });
        var job = _service.Submit("print", "track-counts", meta, "%PDF-1.4\n%c\n"u8.ToArray());
        await Wait("print", job.JobId, "completed");
        var first = await _service.GetPrintTrackingAsync(job.JobId);
        await _runCts.CancelAsync();
        try { await _runTask; } catch (OperationCanceledException) { }

        var restarted = new JobService(_dataDir);
        var next = restarted.Submit("print", "track-counts-2", meta, "%PDF-1.4\n%d\n"u8.ToArray());
        using var run = new CancellationTokenSource();
        var worker = restarted.RunAsync(run.Token);
        try
        {
            Assert.Equal("completed", (await WaitOn(restarted, "print", next.JobId, "completed")).Status);
            var second = await restarted.GetPrintTrackingAsync(next.JobId);
            Assert.Equal("completed", second.State);
            Assert.True(second.Live);
            Assert.NotEqual(first.ExternalJobId, second.ExternalJobId);
            var afterRestart = await restarted.GetPrintTrackingAsync(job.JobId);
            Assert.Equal(first.ExternalJobId, afterRestart.ExternalJobId);
            Assert.Equal("completed", afterRestart.State);
            Assert.False(afterRestart.Live);
        }
        finally
        {
            await run.CancelAsync();
            try { await worker; } catch (OperationCanceledException) { }
        }
    }

    [Fact]
    public void LateSnapshot_DoesNotReviveDeletedJob()
    {
        var repository = new JobRepository(Path.Combine(_dataDir, "otp.db"));
        var observation = new NativeJobObservation(
            PrintJobSources.Mock, "99", "OTP-missing", PrintTrackingStates.Completed, [],
            1, 1, null, null, DateTimeOffset.UtcNow, true);
        Assert.False(repository.TryPersistPrintObservation("print-missing", observation,
            writeBinding: new PrintJobBinding("print-missing", PrintJobSources.Mock, "99", "OTP-missing", null, DateTimeOffset.UtcNow)));
        Assert.Null(repository.GetPrintSnapshot("print-missing"));
    }

    private Task<Job> Wait(string kind, string jobId, string status) => WaitOn(_service, kind, jobId, status);

    private static async Task<Job> WaitOn(JobService service, string kind, string jobId, string status)
    {
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(15);
        Job job;
        do
        {
            job = service.Get(kind, jobId);
            if (job.Status == status) return job;
            await Task.Delay(25);
        } while (DateTime.UtcNow < deadline);
        return job;
    }
}
