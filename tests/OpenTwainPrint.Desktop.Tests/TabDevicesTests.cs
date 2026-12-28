using OpenTwainPrint.Client;
using OpenTwainPrint.Desktop.Services;
using Xunit;

namespace OpenTwainPrint.Desktop.Tests;

public sealed class TabDevicesTests
{
    private static DeviceDto Dev(string id, bool mock, bool? scan, bool? print, bool discovery = false) => new()
    {
        DeviceId = id,
        Name = id,
        Status = "online",
        Mock = mock,
        CanScan = scan,
        CanPrint = print,
        DiscoveryOnly = discovery,
    };

    [Fact]
    public void ScanTab_HidesPrintersAndDiscoveryOnly_RealFirst()
    {
        var mockScan = Dev("mock-scan", true, true, false);
        var realScan = Dev("real-scan", false, true, false);
        var printer = Dev("print-only", false, false, true);
        var viewOnly = Dev("queue", false, true, true, discovery: true);
        var list = TabDevices.ForTab([mockScan, printer, viewOnly, realScan], "scan");
        Assert.Equal(["real-scan", "mock-scan"], list.Select(d => d.DeviceId).ToArray());
    }

    [Fact]
    public void PrintTab_HidesScanners_DoesNotAutoSelect()
    {
        var mockPrint = Dev("mock-print", true, false, true);
        var realPrint = Dev("real-print", false, false, true);
        var scanner = Dev("scan-only", false, true, false);
        var list = TabDevices.ForTab([mockPrint, scanner, realPrint], "print");
        Assert.Equal(["real-print", "mock-print"], list.Select(d => d.DeviceId).ToArray());
        Assert.Null(TabDevices.Restore(list, rememberedId: null));
        Assert.Equal("mock-print", TabDevices.Restore(list, "mock-print")!.DeviceId);
        Assert.Null(TabDevices.Restore(list, "scan-only"));
    }

    [Fact]
    public void MockHint_IsShortAndModeSpecific()
    {
        var mock = Dev("mock", true, true, true);
        var real = Dev("real", false, true, true);
        Assert.Equal("模拟扫描，不会操作真实设备", UiText.DeviceHint(mock, [mock, real], "scan"));
        Assert.Equal("模拟打印，不会出纸", UiText.DeviceHint(mock, [mock, real], "print"));
    }

    [Fact]
    public void NextStep_PrintRequiresPdf()
    {
        var printer = Dev("p", false, false, true);
        Assert.Equal(UiText.PickPdfStep, UiText.NextStep("print", printer, hasPdf: false, true, null, null));
        Assert.Equal(UiText.PickPdfStep, UiText.NextStep("print", device: null, hasPdf: false, false, "请先选择设备", "请先选择设备"));
        Assert.Equal("核对份数与纸盒后打印", UiText.NextStep("print", printer, hasPdf: true, true, null, null));
    }
}
