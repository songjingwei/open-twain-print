using System.Text.Json;
using NAPS2.Scan;
using Xunit;

namespace OpenTwainPrint.Core.Tests;

public sealed class MacDevicesTests
{
    [Fact]
    public void ParseLpstatP_ReadsStatusesAndDeduplicates()
    {
        const string output = """
            printer HP_LaserJet is idle.  enabled since Thu Dec 24 10:00:00 2026
            printer Canon_MFP now printing Canon_MFP-42.  enabled since Thu Dec 24 10:05:00 2026
            printer Office_Disabled disabled since Thu Dec 24 09:00:00 2026 -
            	Paused
            printer HP_LaserJet is idle.  enabled since Thu Dec 24 10:00:00 2026
            """;

        var queues = MacPrintQueueProvider.ParseLpstatP(output);

        Assert.Equal(3, queues.Count);
        Assert.Equal("HP_LaserJet", queues[0].Name);
        Assert.Equal("online", queues[0].Status);
        Assert.Equal("Canon_MFP", queues[1].Name);
        Assert.Equal("busy", queues[1].Status);
        Assert.Equal("Office_Disabled", queues[2].Name);
        Assert.Equal("paused", queues[2].Status);
        Assert.Contains(DeviceTelemetryReasons.Paused, queues[2].Reasons);
    }

    [Fact]
    public void ParseLive_UsesCupsAlertKeywordsAndRetainsSeverity()
    {
        const string output = """
            printer Canon_MFP is idle. enabled since Thu Dec 24 10:05:00 2026
                Description: Office printer, formerly offline
                Alerts: media-empty-report, toner-low-warning
            """;
        var snapshot = MacPrintQueueProvider.ParseLive("Canon_MFP", output);
        Assert.NotNull(snapshot);
        Assert.Equal("online", snapshot.Status);
        Assert.Equal(["media-empty-report", "toner-low-warning"], snapshot.Telemetry.Reasons);
        Assert.Null(snapshot.Telemetry.QueueDepth);
        Assert.Null(MacPrintQueueProvider.ParseLive("Other", output));
    }

    [Fact]
    public void ParseLpstatV_AndGetConnection_ClassifyProtocols()
    {
        const string output = """
            device for USB_Prn: usb://Canon/MF260?serial=123
            device for AirPrint_Prn: dnssd://HP%20LaserJet._ipps._tcp.local./?uuid=abc
            device for Net_Ipp: ipp://192.168.1.20/ipp/print
            device for Virtual_Pdf: cups-pdf:/
            """;

        var uris = MacPrintQueueProvider.ParseLpstatV(output);

        Assert.Equal(("usb", "usb"), MacPrintQueueProvider.GetConnection(uris["USB_Prn"]));
        Assert.Equal(("network", "ipps"), MacPrintQueueProvider.GetConnection(uris["AirPrint_Prn"]));
        Assert.Equal(("network", "ipp"), MacPrintQueueProvider.GetConnection(uris["Net_Ipp"]));
        Assert.Equal(("virtual", null), MacPrintQueueProvider.GetConnection(uris["Virtual_Pdf"]));
    }

    [Fact]
    public void ParseLpoptions_ExtractsPaperSizesTraysDuplexAndColor()
    {
        const string output = """
            PageSize/Media Size: *A4 Letter A3 Custom.WIDTHxHEIGHT
            InputSlot/Media Source: *Auto Tray1 Tray2 BypassTray
            Duplex/2-Sided Printing: *None DuplexNoTumble DuplexTumble
            ColorModel/Color Mode: *RGB Gray
            """;

        var parsed = MacPrintQueueProvider.ParseLpoptions(output);

        Assert.Equal(["A4", "Letter", "A3"], parsed.Sizes.Select(s => s.Name).ToArray());
        Assert.Equal(["Auto", "Tray1", "Tray2", "BypassTray"], parsed.PaperTrays);
        Assert.True(parsed.CanDuplex);
        Assert.Equal(new[] { "longEdge", "shortEdge" }, parsed.DuplexEdges);
        Assert.Equal([true, false], parsed.ColorModes);
        Assert.Equal("ColorModel", parsed.ColorOptionKey);
        Assert.Equal("RGB", parsed.ColorValue);
        Assert.Equal("Gray", parsed.GrayValue);
    }

    [Fact]
    public void ParseLpoptions_FallsBackToA4AndLetterWhenEmpty()
    {
        var parsed = MacPrintQueueProvider.ParseLpoptions("");

        Assert.Equal(["A4", "Letter"], parsed.Sizes.Select(s => s.Name).ToArray());
        Assert.Equal(["default"], parsed.PaperTrays);
        Assert.False(parsed.CanDuplex);
    }

    [Fact]
    public void MacPdfPrinter_EnableAndBuildLpArguments_MapsAllOptions()
    {
        const string lpoptions = """
            PageSize/Media Size: *iso_a4_210x297mm na_letter_8.5x11in
            InputSlot/Media Source: *Tray1 BypassTray
            Duplex/2-Sided Printing: *None DuplexNoTumble
            ColorModel/Color Mode: *RGB Gray
            """;

        var parsed = MacPrintQueueProvider.ParseLpoptions(lpoptions);
        var queue = MacPrintQueueProvider.MapQueue("Canon_MFP", "ipps://192.168.1.50/ipp/print", "online");
        var enabled = MacPdfPrinter.Enable(queue, parsed);

        Assert.False(enabled.DiscoveryOnly);
        Assert.NotNull(enabled.Printer);
        Assert.Equal("cups", enabled.Capabilities.PrintPaperSizes?.Source);
        Assert.Equal(["default", "Tray1", "BypassTray"], enabled.Capabilities.PaperTrays);

        var request = new PrintRequest(
            PaperTray: "BypassTray",
            MediaSize: new MediaSize(210, 297),
            Scaling: "none",
            OffsetMm: (2.54, -1.27),
            Copies: 2,
            Duplex: true,
            Color: false,
            MockScenario: "normal");

        var args = MacPdfPrinter.BuildLpArguments("Canon_MFP", request, parsed, "/tmp/test.pdf");

        Assert.Contains("-d", args);
        Assert.Contains("Canon_MFP", args);
        Assert.Contains("-n", args);
        Assert.Contains("2", args);
        Assert.Contains("media=iso_a4_210x297mm", args);
        Assert.Contains("InputSlot=BypassTray", args);
        Assert.Contains("sides=two-sided-long-edge", args);
        Assert.Equal(new[] { "longEdge" }, parsed.DuplexEdges);
        var shortEdge = MacPdfPrinter.BuildLpArguments("Canon_MFP", request with { DuplexEdge = "shortEdge" },
            parsed with { DuplexEdges = ["shortEdge"] }, "/tmp/test.pdf");
        Assert.Contains("sides=two-sided-short-edge", shortEdge);
        Assert.Contains("print-scaling=none", args);
        Assert.Contains("ColorModel=Gray", args);
        Assert.Contains("page-left=7.2", args);
        Assert.Contains("page-top=-3.6", args);
        Assert.Equal("--", args[^2]);
        Assert.Equal("/tmp/test.pdf", args[^1]);
    }

    [Fact]
    public void MacPdfPrinter_ValidatePdfHeader_RejectsInvalidFiles()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"otp-mac-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        try
        {
            var badPath = Path.Combine(dir, "not-pdf.bin");
            File.WriteAllText(badPath, "hello world");

            var ex = Assert.Throws<JobException>(() => MacPdfPrinter.ValidatePdfHeader(badPath));
            Assert.Equal("print.invalidPdf", ex.Code);

            var goodPath = Path.Combine(dir, "ok.pdf");
            File.WriteAllText(goodPath, "%PDF-1.4\n%%EOF\n");
            MacPdfPrinter.ValidatePdfHeader(goodPath);
        }
        finally
        {
            TestDataDirectory.Delete(dir);
        }
    }

    [Fact]
    public void MacScannerProvider_DiscoversEsclScannerWithMacDeviceId()
    {
        var backend = new FakeEsclBackend();
        var provider = new MacScannerProvider(backend, TimeSpan.FromSeconds(2));

        var devices = provider.Discover();

        var device = Assert.Single(devices);
        Assert.StartsWith("mac-scan-escl-", device.DeviceId);
        Assert.Equal("escl", device.Protocol);
        Assert.Equal("network", device.ConnectionType);
        Assert.NotNull(device.Scanner);
        Assert.False(device.DiscoveryOnly);
    }

    private sealed class FakeEsclBackend : IScannerBackend
    {
        public Task<IReadOnlyList<DiscoveredScanner>> DiscoverAsync(Driver driver)
        {
            if (driver != Driver.Escl) return Task.FromResult<IReadOnlyList<DiscoveredScanner>>([]);
            var device = new ScanDevice(Driver.Escl, "escl-uuid-001", "AirScan MFP");
            return Task.FromResult<IReadOnlyList<DiscoveredScanner>>([new DiscoveredScanner(device, null)]);
        }

        public async IAsyncEnumerable<IScannerPage> ScanAsync(ScanOptions options,
            [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
        {
            await Task.CompletedTask;
            yield break;
        }
    }
}
