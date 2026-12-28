using OpenTwainPrint.Desktop.Services;
using Xunit;

namespace OpenTwainPrint.Desktop.Tests;

public sealed class PreviewSessionTests
{
    [Fact]
    public void StalePageDownload_DoesNotOverwriteCurrent()
    {
        var session = new PreviewSession();
        var first = session.BeginPage("job-a", "p1", 1);
        var second = session.BeginPage("job-a", "p2", 2);

        Assert.False(session.TryCommit(first, "job-a", "p1", 1, [1]));
        Assert.True(session.TryCommit(second, "job-a", "p2", 2, [2, 2]));
        Assert.True(session.TrySnapshotSave(out var jobId, out var pageId, out var seq, out var jpeg));
        Assert.Equal("job-a", jobId);
        Assert.Equal("p2", pageId);
        Assert.Equal(2, seq);
        Assert.Equal(new byte[] { 2, 2 }, jpeg);
    }

    [Fact]
    public void PendingPage_DoesNotExposePreviousPageBytes()
    {
        var session = new PreviewSession();
        var first = session.BeginPage("job-a", "p1", 1);
        Assert.True(session.TryCommit(first, "job-a", "p1", 1, [9]));
        session.BeginPage("job-a", "p2", 2);
        Assert.False(session.TrySnapshotSave(out _, out _, out _, out _));
    }

    [Fact]
    public void SwitchingJobs_DropsPreviousBytes()
    {
        var session = new PreviewSession();
        session.BeginPage("job-a", "p1", 1);
        Assert.True(session.TryCommit(session.Generation, "job-a", "p1", 1, [9]));
        session.Begin("job-b");
        Assert.False(session.TrySnapshotSave(out _, out _, out _, out _));
        Assert.False(session.TryCommit(session.Generation - 1, "job-a", "p1", 1, [9]));
    }
}
