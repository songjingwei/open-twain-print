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
    public void ScanChoices_PreferA4AndFeeder_WhenAvailable()
    {
        var sizes = new PaperSizeInfo[]
        {
            new() { Name = "Letter", WidthMm = 215.9, HeightMm = 279.4 },
            new() { Name = "A4", WidthMm = 210, HeightMm = 297 },
        };
        var caps = new CapabilitiesDto
        {
            Formats = ["jpeg"],
            Dpi = [200, 300],
            ColorModes = ["color", "grayscale"],
            PaperSources = ["flatbed", "feeder"],
            PageSizes = ["Letter", "A4"],
            ScanPaperSizes = new PaperSizeCapabilities { Sizes = sizes },
        };
        var choices = DeviceChoices.ForScan(caps, mockDevice: true, selectedSource: null);
        Assert.Equal("feeder", choices.PaperSource);
        Assert.Equal(new[] { "Letter", "A4" }, choices.PageSizes.Select(s => s.Name).ToArray());
        Assert.Equal("A4", DeviceChoices.PickScanSize(null, choices.PageSizes)!.Name);
        Assert.Null(DeviceChoices.ScanBlockedReason(caps, true, null));
    }

    [Fact]
    public void ScanSizes_FilterByPaperSource_KeepNonA4()
    {
        var letter = new PaperSizeInfo { Name = "Letter", WidthMm = 215.9, HeightMm = 279.4 };
        var a4 = new PaperSizeInfo { Name = "A4", WidthMm = 210, HeightMm = 297 };
        var caps = new CapabilitiesDto
        {
            Formats = ["jpeg"],
            Dpi = [300],
            ColorModes = ["grayscale"],
            PaperSources = ["feeder", "flatbed"],
            PageSizes = ["A4", "Letter"],
            ScanPaperSizes = new PaperSizeCapabilities { Sizes = [a4, letter] },
            ScanSources =
            [
                new ScanSourceCapabilities
                {
                    PaperSource = "feeder",
                    Dpi = [300],
                    ColorModes = ["grayscale"],
                    PageSizes = ["Letter"],
                    PaperSizes = new PaperSizeCapabilities { Sizes = [letter] },
                },
                new ScanSourceCapabilities
                {
                    PaperSource = "flatbed",
                    Dpi = [300],
                    ColorModes = ["grayscale"],
                    PageSizes = ["A4", "Letter"],
                    PaperSizes = new PaperSizeCapabilities { Sizes = [a4, letter] },
                },
            ],
        };

        var feeder = DeviceChoices.ForScan(caps, mockDevice: false, selectedSource: "feeder");
        Assert.Equal(["Letter"], feeder.PageSizes.Select(s => s.Name).ToArray());
        Assert.Equal("Letter", DeviceChoices.PickScanSize("A4", feeder.PageSizes)!.Name);
        Assert.Equal("Letter", feeder.PageSizes[0].Label);
        Assert.DoesNotContain("mm", feeder.PageSizes[0].Label);

        var flatbed = DeviceChoices.ForScan(caps, mockDevice: false, selectedSource: "flatbed");
        Assert.Equal("A4", DeviceChoices.PickScanSize("A4", flatbed.PageSizes)!.Name);
        Assert.Equal(2, flatbed.PageSizes.Count);
    }

    [Fact]
    public void PrintSizes_UseActualMedia_NoHardcodedA4()
    {
        var caps = new CapabilitiesDto
        {
            PaperTrays = ["tray-1"],
            PrintPaperSizes = new PaperSizeCapabilities
            {
                Sizes =
                [
                    new PaperSizeInfo { Name = "Letter", WidthMm = 215.9, HeightMm = 279.4 },
                    new PaperSizeInfo { Name = "Legal", WidthMm = 215.9, HeightMm = 355.6 },
                ],
            },
            PrintOptions = new PrintCapabilities
            {
                MediaSizes =
                [
                    new PrintMediaSize { WidthMm = 215.9, HeightMm = 279.4 },
                    new PrintMediaSize { WidthMm = 215.9, HeightMm = 355.6 },
                ],
                ScalingModes = ["fit"],
                Copies = new CapabilityRange { Min = 1, Max = 9 },
                Duplex = [false, true],
                Color = [true, false],
            },
        };
        var print = DeviceChoices.ForPrint(caps, copies: 2, duplex: true, color: false, tray: null, mediaKey: null, scaling: null);
        Assert.Equal(2, print.Sizes.Count);
        Assert.DoesNotContain(print.Sizes, s => s.Key.Contains("210"));
        Assert.Equal(DeviceChoices.MediaKey(215.9, 279.4), print.Size!.Key);
        Assert.Equal("Letter", print.Size.Label);
        Assert.DoesNotContain("mm", print.Size.Label);
        Assert.Equal(["fit"], print.ScalingModes);
        Assert.Equal("fit", print.Scaling);
        Assert.Equal(1, print.CopiesMin);
        Assert.Equal(9, print.CopiesMax);
        Assert.True(print.CanToggleDuplex);
        Assert.True(print.Duplex);
        Assert.False(print.Color);
        Assert.Null(DeviceChoices.PrintBlockedReason(caps, new DeviceDto { DeviceId = "p", Name = "p", Status = "online", CanPrint = true }));
    }

    [Fact]
    public void SwitchingPrintDevice_DropsUnsupportedSize_PicksDefaultTray()
    {
        var letterOnly = new CapabilitiesDto
        {
            PaperTrays = ["default", "tray-1"],
            PrintOptions = new PrintCapabilities
            {
                MediaSizes = [new PrintMediaSize { WidthMm = 215.9, HeightMm = 279.4 }],
                ScalingModes = ["none", "fit"],
                Copies = new CapabilityRange { Min = 1, Max = 1 },
                Duplex = [false],
                Color = [false],
            },
        };
        var a3 = DeviceChoices.MediaKey(297, 420);
        var print = DeviceChoices.ForPrint(letterOnly, 5, true, true, "missing", a3, "fill");
        Assert.Equal("default", print.PaperTray);
        Assert.Equal(DeviceChoices.MediaKey(215.9, 279.4), print.Size!.Key);
        Assert.Equal("none", print.Scaling);
        Assert.Equal(1, print.CopiesMax);
        Assert.False(print.CanToggleDuplex);
        Assert.False(print.Duplex);
        Assert.False(print.Color);
    }

    [Fact]
    public void DeviceHint_WarnsWhenMockSelectedAndRealExists()
    {
        var mock = new DeviceDto { DeviceId = "mock-01", Name = "Mock", Status = "online", Mock = true, CanScan = true, CanPrint = true };
        var real = new DeviceDto { DeviceId = "scan-1", Name = "Real", Status = "online", Mock = false, CanScan = true };
        var hint = UiText.DeviceHint(mock, [mock, real], "scan");
        Assert.Equal("模拟扫描，不会操作真实设备", hint);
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
        Assert.False(row.CanDelete);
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
                MediaSizes = [new PrintMediaSize { WidthMm = 210, HeightMm = 297 }],
                ScalingModes = ["none"],
                Copies = new CapabilityRange { Min = 1, Max = 1 },
                Duplex = [false],
                Color = [false],
            },
        };
        var print = DeviceChoices.ForPrint(caps, copies: 5, duplex: true, color: true, tray: null, mediaKey: null, scaling: null);
        Assert.Equal(1, print.CopiesMin);
        Assert.Equal(1, print.CopiesMax);
        Assert.False(print.CanToggleDuplex);
        Assert.False(print.CanToggleColor);
        Assert.False(print.Duplex);
        Assert.False(print.Color);
        Assert.Equal("tray-1", print.PaperTray);
        Assert.Equal("none", print.Scaling);
    }
}
