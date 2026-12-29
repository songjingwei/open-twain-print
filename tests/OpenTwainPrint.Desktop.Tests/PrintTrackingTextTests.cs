using OpenTwainPrint.Client;
using OpenTwainPrint.Desktop.Services;
using Xunit;

namespace OpenTwainPrint.Desktop.Tests;

public sealed class PrintTrackingTextTests
{
    [Fact]
    public void Copy_DoesNotClaimPaperLeftThePrinter()
    {
        var tracking = new PrintTrackingDto
        {
            JobId = "p1",
            Source = PrintTrackingSources.Windows,
            ExternalJobId = "42",
            State = PrintTrackingStates.Processing,
            Reasons = ["media-jam"],
            ImpressionsCompleted = 1,
            ImpressionsTotal = null,
            SheetsCompleted = 1,
            SheetsTotal = null,
            ObservedAt = DateTimeOffset.UtcNow,
            Live = true,
        };
        Assert.Equal("作业处理中", PrintTrackingText.StateLabel(tracking.State, tracking.Source));
        Assert.Equal("队列报告完成", PrintTrackingText.StateLabel(PrintTrackingStates.Completed, PrintTrackingSources.Windows));
        Assert.Equal("设备报告完成", PrintTrackingText.StateLabel(PrintTrackingStates.Completed, PrintTrackingSources.Ipp));
        var details = string.Join('\n', PrintTrackingText.Details(tracking));
        Assert.Contains("已处理 1 面（总数未知）", details);
        Assert.Contains("请核对纸张，勿自动重印", details);
        Assert.DoesNotContain("作业来源", details);
        Assert.DoesNotContain("跟踪状态", details);
        Assert.DoesNotContain("正在出纸", details);
        Assert.DoesNotContain("出纸完成", details);
        Assert.True(PrintTrackingText.IsFault(tracking));
        var completed = new JobDto { JobId = "p1", DeviceId = "d", Kind = JobKinds.Print, Status = JobStatuses.Completed };
        Assert.Equal("已提交", PrintTrackingText.JobStatusLabel(completed, tracking));
        Assert.Equal("已完成", PrintTrackingText.JobStatusLabel(completed, null));
        var row = new OpenTwainPrint.Desktop.ViewModels.JobRow(completed, tracking, trackingOpen: true);
        Assert.Equal("已提交", row.StatusLabel);
        Assert.True(row.TrackingOpen);
        Assert.True(row.TrackingFault);
        Assert.Contains("卡纸", row.TrackingDetails);
    }

    [Fact]
    public void Unavailable_KeepsPollingWhileAgentJobIsActive()
    {
        var tracking = PrintTrackingText.Unavailable("p1");
        var running = new JobDto { JobId = "p1", DeviceId = "d", Kind = JobKinds.Print, Status = JobStatuses.Running };
        Assert.False(PrintTrackingText.ShouldStopPolling(tracking, running, unsupported: false, softFailures: 0));
        Assert.False(PrintTrackingText.ShouldStopPolling(tracking, new JobDto { JobId = "p1", DeviceId = "d", Kind = JobKinds.Print, Status = JobStatuses.Accepted }, false, 0));
        Assert.True(PrintTrackingText.ShouldStopPolling(tracking, new JobDto { JobId = "p1", DeviceId = "d", Kind = JobKinds.Print, Status = JobStatuses.Completed }, false, 0));
        Assert.True(PrintTrackingText.ShouldStopPolling(tracking, running, unsupported: true, softFailures: 0));
        Assert.False(PrintTrackingText.ShouldStopPolling(tracking, running, unsupported: false, softFailures: 4));
        Assert.True(PrintTrackingText.ShouldStopPolling(tracking, new JobDto { JobId = "p1", DeviceId = "d", Kind = JobKinds.Print, Status = JobStatuses.Completed }, false, 4));
        Assert.True(PrintTrackingText.ShouldStopPolling(tracking, running, unsupported: false, softFailures: 0, collapsed: true));
        Assert.Equal("无法查询设备作业", PrintTrackingText.StateLabel(PrintTrackingStates.Unavailable));
    }
}
