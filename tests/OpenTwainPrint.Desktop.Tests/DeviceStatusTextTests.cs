using OpenTwainPrint.Client;
using OpenTwainPrint.Desktop.Services;
using Xunit;

namespace OpenTwainPrint.Desktop.Tests;

public sealed class DeviceStatusTextTests
{
    [Fact]
    public void Printer_DoesNotShowAdfUnknown_AndIgnoresInvalidRemain()
    {
        var device = new DeviceDto
        {
            DeviceId = "canon",
            Name = "Canon",
            Status = "idle",
            CanScan = false,
            CanPrint = true,
            Telemetry = new DeviceTelemetryDto
            {
                ObservedAt = DateTimeOffset.UtcNow,
                Source = "windows-spooler+ipp",
                Live = true,
                AcceptingJobs = true,
                Reasons = ["media-empty-report"],
                FeederHasPaper = null,
                QueueDepth = 2,
                LocalQueueDepth = 0,
                Trays =
                [
                    new() { Id = "ipp:tray-1", Name = "Tray 1", HasPaper = false, Level = 0, Capacity = 250 },
                    new() { Id = "ipp:tray-2", Name = "Tray 2", HasPaper = false },
                    new() { Id = "ipp:tray-3", Name = "Tray 3", HasPaper = false },
                    new() { Id = "ipp:tray-4", Name = "Tray 4", HasPaper = false },
                    new() { Id = "byPassTray", Name = "Stack Bypass", HasPaper = true, Level = 200, Capacity = 100 },
                ],
                Supplies =
                [
                    new() { Name = "Black", Percent = 80 },
                    new() { Name = "Yellow", Percent = 140 },
                ],
            },
        };

        Assert.True(DeviceStatusText.NeedsAttention(device, "print"));
        var summary = DeviceStatusText.Summary(device, "print");
        Assert.Contains("空闲", summary);
        Assert.DoesNotContain("idle", summary);
        Assert.Contains("4 个纸盒无纸", summary);
        Assert.DoesNotContain("缺纸", summary);
        Assert.DoesNotContain("ADF", summary);
        Assert.Equal("缺纸（报告）", DeviceStatusText.ReasonLabel("media-empty-report"));
        Assert.False(DeviceStatusText.IsBlockingReason("media-empty-report"));
        Assert.Null(DeviceStatusText.TrayRemain(device.Telemetry!.Trays[4]));
        Assert.Equal("黄色碳粉（Yellow）：未知", DeviceStatusText.SupplyLine(device.Telemetry.Supplies[1]));
        Assert.Null(DeviceStatusText.FeederLine(device, "print"));
        var details = DeviceStatusText.Details(device, "print");
        Assert.Contains(details, line => line.StartsWith("提示：") && line.Contains("缺纸（报告）"));
        Assert.Contains("手动送纸：有纸", details);
        Assert.Contains("黑色碳粉（Black）：80%", details);
        Assert.Contains("实时 · Windows 打印队列 与 IPP 设备", details);
        Assert.Contains("本机排队 0 项", details);
        Assert.Contains("设备排队 2 项", details);
        Assert.DoesNotContain(details, line => line.StartsWith("异常："));
    }

    [Theory]
    [InlineData("adf-loaded", true, "ADF 有纸")]
    [InlineData("scanner-adf-empty", false, "ADF 无纸")]
    public void Loaded_IsNotAFault_AndAdfIsNotDuplicated(string reason, bool hasPaper, string label)
    {
        var device = new DeviceDto
        {
            DeviceId = "s",
            Name = "Scanner",
            Status = "loaded",
            CanScan = true,
            Telemetry = new DeviceTelemetryDto
            {
                ObservedAt = DateTimeOffset.UtcNow,
                Source = "escl",
                Live = true,
                Reasons = [reason],
                FeederHasPaper = hasPaper,
            },
        };
        Assert.Equal(!hasPaper, DeviceStatusText.NeedsAttention(device, "scan"));
        Assert.False(DeviceStatusText.NeedsAttention(device, "print"));
        Assert.Equal($"就绪 · {label}", DeviceStatusText.Summary(device, "scan"));
        Assert.DoesNotContain("loaded", DeviceStatusText.Summary(device, "scan"));
        var details = DeviceStatusText.Details(device, "scan");
        Assert.Equal(1, details.Count(line => line.Contains("ADF")));
        Assert.DoesNotContain(details, line => line.StartsWith("异常："));
    }

    [Fact]
    public void CachedOnline_IsNotLive()
    {
        var device = new DeviceDto
        {
            DeviceId = "q",
            Name = "Queue",
            Status = "online",
            CanPrint = true,
            CanScan = false,
            Telemetry = new DeviceTelemetryDto
            {
                ObservedAt = DateTimeOffset.UtcNow,
                Source = "windows-spooler",
                Live = false,
                Reasons = [],
            },
        };
        Assert.False(DeviceStatusText.NeedsAttention(device, "print"));
        Assert.Equal("非实时 · 在线", DeviceStatusText.Summary(device, "print"));
        Assert.DoesNotContain("online", DeviceStatusText.Summary(device, "print"));
        Assert.StartsWith("缓存", DeviceStatusText.Details(device, "print")[0]);
    }

    [Fact]
    public void JobProgress_DoesNotInventPercent()
    {
        var submitting = new JobDto
        {
            JobId = "p",
            DeviceId = "d",
            Status = JobStatuses.Running,
            Progress = new JobProgressDto { Stage = "submitting", Current = 0, Total = null },
        };
        Assert.Equal("正在提交（页数未知）", DeviceStatusText.JobProgressLine(submitting));
        Assert.Equal("已提交到系统或设备（不等于出纸）", DeviceStatusText.JobProgressLine(new JobDto
        {
            JobId = "p2",
            DeviceId = "d",
            Status = JobStatuses.Running,
            Progress = new JobProgressDto { Stage = "submitted", Current = 3, Total = null },
        }));
    }
}
