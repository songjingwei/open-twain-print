using OpenTwainPrint.Client;
using OpenTwainPrint.Desktop.Services;
using OpenTwainPrint.Desktop.ViewModels;
using Xunit;

namespace OpenTwainPrint.Desktop.Tests;

public sealed class JobProgressTests
{
    [Fact]
    public void Banner_UsesLatestCompletedStatus_WhenPagesAreReady()
    {
        var completed = new JobRow(new JobDto
        {
            JobId = "scan-1",
            Kind = JobKinds.Scan,
            DeviceId = "mock-01",
            Status = JobStatuses.Completed,
            PageCount = 3,
            CreatedAt = DateTimeOffset.UtcNow,
        });
        var banner = JobProgress.Banner([completed], "scan-1");
        Assert.Equal("扫描已完成 · 已处理 3 页", banner);
        Assert.DoesNotContain("执行中", banner);
    }

    [Fact]
    public void Banner_PrefersPreviewJob_OverOlderActivePrint()
    {
        var print = new JobRow(new JobDto
        {
            JobId = "print-1",
            Kind = JobKinds.Print,
            DeviceId = "p",
            Status = JobStatuses.Running,
            CreatedAt = DateTimeOffset.UtcNow.AddMinutes(-1),
        });
        var scan = new JobRow(new JobDto
        {
            JobId = "scan-2",
            Kind = JobKinds.Scan,
            DeviceId = "s",
            Status = JobStatuses.Failed,
            PageCount = 1,
            CreatedAt = DateTimeOffset.UtcNow,
        });
        Assert.Equal("扫描失败 · 已处理 1 页 · 扫描失败，请检查设备后重试", JobProgress.Banner([print, scan], "scan-2"));
        Assert.Equal("打印执行中", JobProgress.Banner([print, scan], "scan-2", JobKinds.Print));
        Assert.Equal("扫描失败 · 已处理 1 页 · 扫描失败，请检查设备后重试", JobProgress.Banner([print, scan], "scan-2", JobKinds.Scan));
    }

    [Fact]
    public void BannerAndRow_KeepProgressWithJamAndPausedPrint()
    {
        var failed = new JobRow(new JobDto
        {
            JobId = "scan-jam",
            Kind = JobKinds.Scan,
            DeviceId = "s",
            Status = JobStatuses.Failed,
            PageCount = 3,
            ErrorCode = "device.paperJam",
            Progress = new JobProgressDto { Stage = "scanning", Current = 3, Total = null },
            CreatedAt = DateTimeOffset.UtcNow,
        });
        var paused = new JobRow(new JobDto
        {
            JobId = "print-pause",
            Kind = JobKinds.Print,
            DeviceId = "p",
            Status = JobStatuses.Paused,
            PageCount = 1,
            ErrorCode = "device.outOfPaper",
            Progress = new JobProgressDto { Stage = "spooling", Current = 1, Total = 4 },
            CreatedAt = DateTimeOffset.UtcNow,
        });
        Assert.Equal("已扫描 3 面", failed.PageLabel);
        Assert.Equal("卡纸", failed.ErrorLabel);
        Assert.True(failed.CanDelete);
        Assert.Equal("扫描失败 · 已扫描 3 面 · 卡纸", JobProgress.Format(failed));
        Assert.Equal("已送队列 1/4 页", paused.PageLabel);
        Assert.Equal("缺纸", paused.ErrorLabel);
        Assert.True(paused.CanResume);
        Assert.Equal("打印已暂停 · 已送队列 1/4 页 · 缺纸", JobProgress.Format(paused));
    }

    [Fact]
    public void ChoiceLabels_AreChinese_KeepWireValue()
    {
        Assert.Equal("灰度", UiText.Protocol("grayscale"));
        Assert.Equal("自动进纸", UiText.Protocol("feeder"));
        Assert.Equal("手送纸盒", UiText.Tray("byPassTray"));
        Assert.Equal("自动", UiText.Tray("自动选择"));
        Assert.Equal("纸盒 4", UiText.Tray("ipp:tray-4"));
        Assert.Equal("纸盒 2", UiText.Tray("Drawer 2"));
        Assert.Equal("黑白", UiText.Protocol("blackWhite"));
        Assert.Equal("黑白", UiText.Protocol("BLACKWHITE"));
        Assert.Equal("300 DPI", UiText.Dpi(300));
        var color = new ChoiceOption("grayscale", UiText.Protocol("grayscale"));
        Assert.Equal("grayscale", color.Value);
        Assert.Equal("灰度", color.ToString());
    }
}
