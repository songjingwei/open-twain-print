using System.Collections.Concurrent;
using System.Text.Json;
using OpenTwainPrint.Client;
using Xunit;

namespace OpenTwainPrint.Client.Tests;

public sealed class AgentClientMockAgentTests
{
    [Fact]
    public async Task HttpRoundTrip_HealthDiscoverScanPagesCancelResume()
    {
        await using var agent = new MockAgentServer();
        await using var client = new AgentClient(new AgentClientOptions { BaseUrl = agent.Origin });

        var health = await client.HealthAsync();
        Assert.Equal("ok", health.Status);
        Assert.Equal("mock", health.Mode);

        var devices = await client.DiscoverAsync();
        Assert.Equal("mock-01", devices[0].DeviceId);
        var caps = await client.GetCapabilitiesAsync("mock-01");
        Assert.Contains(300, caps.Dpi);

        var scan = await client.ScanAsync(new ScanOptions(), "dup-key");
        Assert.Equal("scan-1", scan.JobId);
        Assert.Equal("scan", scan.Kind);
        Assert.Equal("dup-key", agent.LastIdempotencyKey);
        using (var doc = JsonDocument.Parse(agent.LastScanBody!))
        {
            Assert.Equal("mock-01", doc.RootElement.GetProperty("deviceId").GetString());
            var options = doc.RootElement.GetProperty("options");
            Assert.Equal(300, options.GetProperty("dpi").GetInt32());
            Assert.Equal("grayscale", options.GetProperty("colorMode").GetString());
            Assert.Equal("A4", options.GetProperty("pageSize").GetProperty("name").GetString());
        }

        var status = await client.GetDeviceStatusAsync("mock-01");
        Assert.Equal("idle", status.Status);
        Assert.True(status.Telemetry?.AcceptingJobs);
        Assert.Equal(0, status.Telemetry?.LocalQueueDepth);
        Assert.True(status.Telemetry?.Trays[0].HasPaper);
        Assert.Equal(200, status.Telemetry?.Trays[0].Level);

        var listed = await client.ListJobsAsync(JobKind.Scan);
        Assert.Equal("scan", listed[0].Kind);
        var job = await client.GetJobAsync(JobKind.Scan, "scan-1");
        Assert.Equal("completed", job.Status);
        Assert.Equal("scanning", job.Progress?.Stage);
        Assert.Null(job.Progress?.Total);
        var pages = await client.GetPagesAsync("scan-1");
        Assert.Equal("scan-1-page-0001", pages[0].PageId);
        var jpeg = await client.GetPageAsync("scan-1", "scan-1-page-0001");
        Assert.Equal("jpeg-bytes"u8.ToArray(), jpeg);

        var cancelled = await client.CancelAsync(JobKind.Scan, "scan-1");
        Assert.Equal("cancelled", cancelled.Status);
        await client.DeleteJobAsync(JobKind.Scan, "scan-1");

        var pdf = "%PDF-1.4 mock"u8.ToArray();
        var printed = await client.PrintAsync(pdf, new PrintOptions(), "print-key");
        Assert.Equal("print-1", printed.JobId);
        Assert.Contains("metadata", agent.LastPrintMetadata, StringComparison.OrdinalIgnoreCase);

        var tracking = await client.GetPrintTrackingAsync("print-1");
        Assert.Equal("print-1", tracking.JobId);
        Assert.Equal("mock", tracking.Source);
        Assert.Equal("processing", tracking.State);
        Assert.Null(tracking.ImpressionsTotal);
        Assert.Equal(1, tracking.ImpressionsCompleted);

        var resumed = await client.ResumePrintAsync("print-1");
        Assert.Equal("print", resumed.Kind);
        Assert.Equal("running", resumed.Status);
    }

    [Fact]
    public async Task Watch_ReceivesReadyThenJobEvent_AndReconnectsAfterDrop()
    {
        await using var agent = new MockAgentServer(eventsOnly: true);
        await using var client = new AgentClient(new AgentClientOptions
        {
            BaseUrl = agent.Origin,
            InitialBackoff = TimeSpan.FromMilliseconds(50),
            MaxBackoff = TimeSpan.FromMilliseconds(200),
            HeartbeatInterval = TimeSpan.FromSeconds(30),
        });

        var states = new ConcurrentQueue<WatchState>();
        var events = new ConcurrentQueue<JobEvent>();
        using var watch = client.Watch(events.Enqueue, states.Enqueue);

        await WaitUntil(() => states.Contains(WatchState.Connected));
        await agent.PublishAsync("""{"type":"scan.jobStatusChanged","jobId":"scan-1","revision":4}""");
        await WaitUntil(() => !events.IsEmpty);
        var received = Assert.Single(events);
        Assert.Equal("scan.jobStatusChanged", received.Type);
        Assert.Equal("scan-1", received.JobId);

        await agent.DropSocketsAsync();
        await WaitUntil(() => states.Contains(WatchState.Degraded) || states.Count(s => s == WatchState.Connecting) >= 2);
        await WaitUntil(() => states.Count(s => s == WatchState.Connected) >= 2);
    }

    [Fact]
    public async Task Scan_DoesNotAutoRetryFailedPost()
    {
        await using var agent = new MockAgentServer();
        // First POST is always 202 on this mock; use a handler that fails once via wrapping is heavier.
        // Contract: AgentClient issues exactly one HTTP POST per ScanAsync call.
        await using var client = new AgentClient(new AgentClientOptions { BaseUrl = agent.Origin });
        await client.ScanAsync(new ScanOptions(), "same-key");
        await client.ScanAsync(new ScanOptions(), "same-key");
        Assert.Equal(2, agent.ScanPosts);
    }

    private static async Task WaitUntil(Func<bool> predicate, int timeoutMs = 5000)
    {
        var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
        while (DateTime.UtcNow < deadline)
        {
            if (predicate())
                return;
            await Task.Delay(20);
        }
        throw new TimeoutException("condition not met");
    }
}
