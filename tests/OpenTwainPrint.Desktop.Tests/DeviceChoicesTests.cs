using OpenTwainPrint.Client;
using OpenTwainPrint.Desktop.Services;
using OpenTwainPrint.Desktop.ViewModels;
using Xunit;

namespace OpenTwainPrint.Desktop.Tests;

public sealed class DeviceChoicesTests
{
    [Fact]
    public void ScanBlocked_WhenNoJpeg()
    {
        var caps = new CapabilitiesDto { Formats = ["pdf"], Dpi = [300], ColorModes = ["grayscale"], PaperSources = ["feeder"], PageSizes = ["A4"] };
        Assert.Equal("当前设备不支持 JPEG 扫描", DeviceChoices.ScanBlockedReason(caps, false, "feeder"));
    }

    [Fact]
    public void ScanChoices_PreferA4AndFeeder_ForMock()
    {
        var caps = new CapabilitiesDto
        {
            Formats = ["jpeg"],
            Dpi = [200, 300],
            ColorModes = ["color", "grayscale"],
            PaperSources = ["flatbed", "feeder"],
            PageSizes = ["Letter", "A4"],
        };
        var choices = DeviceChoices.ForScan(caps, mockDevice: true, selectedSource: null);
        Assert.Equal(["feeder"], choices.PaperSources);
        Assert.Equal("A4", Assert.Single(choices.PageSizes));
        Assert.Null(DeviceChoices.ScanBlockedReason(caps, true, null));
    }

    [Fact]
    public void DeviceHint_WarnsWhenMockSelectedAndRealExists()
    {
        var mock = new DeviceDto { DeviceId = "mock-01", Name = "Mock", Status = "online", Mock = true, CanScan = true, CanPrint = true };
        var real = new DeviceDto { DeviceId = "scan-1", Name = "Real", Status = "online", Mock = false, CanScan = true };
        var hint = UiText.DeviceHint(mock, [mock, real], "scan");
        Assert.Contains("模拟设备", hint);
        Assert.Contains("手选真机", hint);
    }

    [Fact]
    public void CanSubmit_RejectsDiscoveryOnly()
    {
        var queue = new DeviceDto { DeviceId = "q", Name = "FILE:", Status = "online", DiscoveryOnly = true, CanPrint = true };
        Assert.False(UiText.CanSubmitPrint(queue));
        Assert.False(UiText.CanSubmitScan(queue));
    }

    [Fact]
    public void JobRow_UnknownDisallowsReprintHint()
    {
        var row = new JobRow(new JobDto
        {
            JobId = "j1",
            Kind = JobKinds.Print,
            DeviceId = "p1",
            Status = JobStatuses.Unknown,
            CreatedAt = DateTimeOffset.UtcNow,
        });
        Assert.True(row.IsUnknown);
        Assert.False(row.CanCancel);
        Assert.Contains("未知", row.StatusLabel);
    }

    [Fact]
    public void PrintChoices_WindowsStyle_CopiesMaxOne_AndMonoForcesColorOff()
    {
        var caps = new CapabilitiesDto
        {
            PaperTrays = ["tray-1"],
            PrintOptions = new PrintCapabilities
            {
                Copies = new CapabilityRange { Min = 1, Max = 1 },
                Duplex = [false],
                Color = [false],
            },
        };
        var print = DeviceChoices.ForPrint(caps, copies: 5, duplex: true, color: true, tray: null);
        Assert.Equal(1, print.CopiesMin);
        Assert.Equal(1, print.CopiesMax);
        Assert.False(print.CanToggleDuplex);
        Assert.False(print.CanToggleColor);
        Assert.False(print.Duplex);
        Assert.False(print.Color);
        Assert.Equal("tray-1", print.PaperTray);
    }
}
