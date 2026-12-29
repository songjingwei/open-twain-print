using System.Runtime.InteropServices;
using System.Text.Json;
using Xunit;
using Xunit.Abstractions;

namespace OpenTwainPrint.Core.Tests;

public class WindowsPrintingTests(ITestOutputHelper output)
{
    private static readonly MediaSize A4 = new(210, 297);
    private static readonly PrintRequest Options = new("default", A4, "none", (0, 0), 1, false, true, "normal");

    private sealed class PendingPrinter : IPrinterAdapter
    {
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Finish { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public void Validate(JsonElement request) { }
        public Task PrintAsync(JsonElement request, string pdfPath, Func<string, Task> pauseAsync, CancellationToken cancellationToken)
        {
            Started.SetResult();
            return Finish.Task.WaitAsync(cancellationToken);
        }
    }

    [Fact]
    public async Task CannotCancelDuringSpoolingAndUncertainOutputIsNeverReplayed()
    {
        var printer = new PendingPrinter();
        var queue = WindowsPrintQueueProvider.MapQueue("Test", "USB001", "Test", 0, 0) with
            { DiscoveryOnly = false, Printer = printer };
        var provider = new WindowsPrintQueueProvider(() => [queue], TimeSpan.FromSeconds(2));
        var dir = Directory.CreateTempSubdirectory();
        var jobs = new JobService(dir.FullName, provider);
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var worker = jobs.RunAsync(stop.Token);
        try
        {
            var request = JsonSerializer.SerializeToElement(new { deviceId = queue.DeviceId });
            var pdf = MockWorksheet.CreateMarksPdf(1);
            var active = jobs.Submit("print", "first", request, pdf);
            await printer.Started.Task.WaitAsync(stop.Token);
            var queued = jobs.Submit("print", "second", request, pdf);
            Assert.Equal("cancelled", jobs.Cancel("print", queued.JobId).Status);
            var error = Assert.Throws<JobException>(() => jobs.Cancel("print", active.JobId));
            Assert.Equal("job.notCancellable", error.Code);
            printer.Finish.SetException(new JobException(409, JobErrorCodes.PrintOutcomeUnknown, "Uncertain"));
            while (jobs.Submit("print", "first", request, pdf).Status == "running")
                await Task.Delay(20, stop.Token);
            var retry = jobs.Submit("print", "first", request, pdf);
            Assert.Equal(active.JobId, retry.JobId);
            Assert.Equal("unknown", retry.Status);
        }
        finally
        {
            await stop.CancelAsync();
            try { await worker; } catch (OperationCanceledException) { }
            TestDataDirectory.Delete(dir.FullName);
        }
    }

    [Fact]
    public void NormalizePaperTrays_KeepsDefaultFirstAndDeduplicatesDriverNames()
    {
        if (!OperatingSystem.IsWindows()) return;
        CheckPaperTrayNormalization();
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static void CheckPaperTrayNormalization()
    {
        Assert.Equal(["default"], WindowsPdfPrinter.NormalizePaperTrays([]));
        Assert.Equal(
            ["default", "Tray 1", "纸盒 2", "Bypass Tray"],
            WindowsPdfPrinter.NormalizePaperTrays([null, "", "  ", "Default", " Tray 1 ", "tray 1", "Bypass Tray", "纸盒 2"]));
    }

    [Fact]
    public void WindowsSettings_AppliesSelectedPaperTrayAndRejectsMissingTray()
    {
        if (!OperatingSystem.IsWindows()) return;
        CheckPaperTraySelection();
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static void CheckPaperTraySelection()
    {
        const string name = "Microsoft Print to PDF";
        var probe = new System.Drawing.Printing.PrinterSettings { PrinterName = name };
        if (!probe.IsValid) return;

        var defaultSettings = WindowsPdfPrinter.Settings(name, Options);
        Assert.True(defaultSettings.IsValid);

        var missing = Assert.Throws<JobException>(() =>
            WindowsPdfPrinter.Settings(name, Options with { PaperTray = "NonExistentTray-999" }));
        Assert.Equal(409, missing.StatusCode);
        Assert.Equal("device.capabilityMismatch", missing.Code);

        var driverTray = WindowsPdfPrinter.NormalizePaperTrays(
            probe.PaperSources.Cast<System.Drawing.Printing.PaperSource>().Select(s => s.SourceName))
            .Skip(1).FirstOrDefault();
        if (driverTray is not null)
        {
            var selected = WindowsPdfPrinter.Settings(name, Options with { PaperTray = driverTray });
            Assert.Equal(driverTray, selected.DefaultPageSettings.PaperSource.SourceName.Trim(), ignoreCase: true);
        }
    }

    [Fact]
    public void ReportedCopiesMax_UsesDriverValueClampedToShortAndFallsBackToOne()
    {
        if (!OperatingSystem.IsWindows()) return;
        CheckReportedCopiesMaxBounds();
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static void CheckReportedCopiesMaxBounds()
    {
        Assert.Equal(1, WindowsPdfPrinter.ReportedCopiesMax(0));
        Assert.Equal(1, WindowsPdfPrinter.ReportedCopiesMax(-1));
        Assert.Equal(1, WindowsPdfPrinter.ReportedCopiesMax(1));
        Assert.Equal(9999, WindowsPdfPrinter.ReportedCopiesMax(9999));
        Assert.Equal(short.MaxValue, WindowsPdfPrinter.ReportedCopiesMax(short.MaxValue + 1));
    }

    [Fact]
    public void WindowsEnable_ReportsDriverCopiesMaxClampedToShort()
    {
        if (!OperatingSystem.IsWindows()) return;
        CheckReportedCopiesMax();
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static void CheckReportedCopiesMax()
    {
        foreach (string name in System.Drawing.Printing.PrinterSettings.InstalledPrinters)
        {
            var probe = new System.Drawing.Printing.PrinterSettings { PrinterName = name };
            if (!probe.IsValid) continue;
            var queue = WindowsPrintQueueProvider.MapQueue(name, "USB001", "test-driver", 0, 0);
            var enabled = WindowsPdfPrinter.Enable(queue);
            if (enabled.Printer is not WindowsPdfPrinter) continue;
            var expected = WindowsPdfPrinter.ReportedCopiesMax(probe);
            Assert.Equal(expected, enabled.Capabilities.PrintOptions!.Copies.Max);
            Assert.Equal(1, enabled.Capabilities.PrintOptions.Copies.Min);
            Assert.InRange(expected, 1, WindowsPdfPrinter.CopiesMaxCeiling);
            if (probe.MaximumCopies < 1)
                Assert.Equal(1, expected);
            else if (probe.MaximumCopies > WindowsPdfPrinter.CopiesMaxCeiling)
                Assert.Equal(WindowsPdfPrinter.CopiesMaxCeiling, expected);
            else
                Assert.Equal(probe.MaximumCopies, expected);
        }
    }

    [Fact]
    public void WindowsSettings_AppliesCopiesToDevModeAndRejectsAboveDriverMax()
    {
        if (!OperatingSystem.IsWindows()) return;
        CheckCopiesApplication();
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static void CheckCopiesApplication()
    {
        foreach (string name in System.Drawing.Printing.PrinterSettings.InstalledPrinters)
        {
            var probe = new System.Drawing.Printing.PrinterSettings { PrinterName = name };
            if (!SupportsTestPaper(probe)) continue;

            var one = WindowsPdfPrinter.Settings(name, Options);
            Assert.Equal(1, one.Copies);
            Assert.Equal(1, PeekDevModeCopies(one));

            var max = WindowsPdfPrinter.ReportedCopiesMax(probe);
            var over = Assert.Throws<JobException>(() =>
                WindowsPdfPrinter.Settings(name, Options with { Copies = max + 1 }));
            Assert.Equal(409, over.StatusCode);
            Assert.Equal("device.capabilityMismatch", over.Code);

            if (max < 2) continue;
            var copies = Math.Min(2, max);
            var applied = WindowsPdfPrinter.Settings(name, Options with { Copies = copies });
            Assert.Equal(copies, applied.Copies);
            Assert.Equal(copies, PeekDevModeCopies(applied));
            // CreateDC only — never StartDoc/Submit against a real queue here.
            using var dc = new WindowsPrintContext(applied);
            _ = dc.Layout(Options with { Copies = copies });
        }
    }

    [Fact]
    public void RealPrintOptionsRejectSimulationAndUnsupportedSettings()
    {
        var caps = new DeviceCapabilities([], [], [], [], [], ["default"], 0,
            PrintOptions: new([A4], ["none"], new(1, 1), [false], [true], new(-10, 10)),
            PrintPaperSizes: new([new("A4", 210, 297)], [], "driver"));
        var fields = new Dictionary<string, object>
        {
            ["paperTray"] = "default", ["mediaSize"] = new { widthMm = 210, heightMm = 297 }, ["scaling"] = "none",
            ["offsetMm"] = new { x = 0, y = 0 }, ["copies"] = 1, ["duplex"] = false, ["color"] = true
        };
        PrintRequest Parse() => RequestValidation.GetPrintOptions(JsonSerializer.SerializeToElement(new { options = fields }), caps);
        Assert.Equal(Options, Parse());
        fields["mockScenario"] = "normal";
        Assert.Throws<JobException>(Parse);
        fields.Remove("mockScenario");
        fields["copies"] = 2;
        Assert.Throws<JobException>(Parse);
        fields["copies"] = 1;
        fields["duplex"] = true;
        Assert.Throws<JobException>(Parse);
    }

    [Fact]
    public void FlipEdge_RequiresDuplexAndAnAdvertisedEdge()
    {
        var caps = new MockDeviceProvider().Find(MockDeviceProvider.PrinterId)!.Capabilities;
        PrintRequest Parse(bool duplex, string duplexEdge) => RequestValidation.GetPrintOptions(
            JsonSerializer.SerializeToElement(new { options = new { paperTray = "byPassTray", mediaSize = new { widthMm = 210, heightMm = 297 },
                scaling = "none", offsetMm = new { x = 0, y = 0 }, copies = 1, duplex, duplexEdge, color = true } }), caps);
        Assert.Equal("shortEdge", Parse(true, "shortEdge").DuplexEdge);
        Assert.Throws<JobException>(() => Parse(false, "longEdge"));
        Assert.Throws<JobException>(() => Parse(true, "other"));
        caps = caps with { PrintOptions = caps.PrintOptions! with { DuplexEdges = ["longEdge"] } };
        Assert.Throws<JobException>(() => Parse(true, "shortEdge"));
    }

    [Fact]
    public void RendersMarksAndRejectsInvalidOrWrongSizeBeforeSpooling()
    {
        if (!OperatingSystem.IsWindows() || RuntimeInformation.ProcessArchitecture != Architecture.X64) return;
        CheckRendering();
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static void CheckRendering()
    {
        var bytes = MockWorksheet.CreateMarksPdf(2);
        Assert.Throws<JobException>(() => new PdfPrintPages([1, 2], A4));
        Assert.Throws<JobException>(() => new PdfPrintPages(bytes, new(297, 420)));
        using (var fitted = new PdfPrintPages(bytes, new(100, 200), fit: true))
        {
            Assert.Equal(2, fitted.Count);
            fitted.Render(0, ptr => Assert.NotEqual(IntPtr.Zero, ptr));
        }
        using var pdf = new PdfPrintPages(bytes, A4);
        var shifted = WindowsPdfPrinter.RenderForIpp(pdf, Options with { OffsetMm = (1, -1) }, CancellationToken.None);
        using var roundTrip = new PdfPrintPages(shifted, A4);
        Assert.Equal(2, roundTrip.Count);
        Assert.Equal(2, pdf.Count);
        Assert.Equal(2480, pdf.Width);
        for (int i = 0; i < pdf.Count; i++)
        {
            pdf.Render(i, ptr =>
            {
                int[] pixels = new int[pdf.Width * pdf.Height];
                Marshal.Copy(ptr, pixels, 0, pixels.Length);
                Assert.Contains(pixels, p => ((p >> 16) & 255) > (p & 255) + 80);
            });
        }
    }

    [Fact]
    public void VirtualPdfQueueRoundTripsTwoPagesWhenRequested()
    {
        if (!OperatingSystem.IsWindows() || Environment.GetEnvironmentVariable("OTP_TEST_VIRTUAL_PDF") != "1") return;
        const string name = "Microsoft Print to PDF";
        var queue = new WindowsPrintQueueProvider().Find(WindowsPrintQueueProvider.MapQueue(name, null, null, 0, 0).DeviceId);
        Assert.Equal("Microsoft Print To PDF", queue?.DriverName, ignoreCase: true);
        Assert.Equal("PORTPROMPT:", queue!.QueuePort);
        var file = Path.Combine(Path.GetTempPath(), $"otp-{Guid.NewGuid():N}.pdf");
        try
        {
            using var pdf = new PdfPrintPages(MockWorksheet.CreateMarksPdf(2), A4);
            using var dc = new WindowsPrintContext(WindowsPdfPrinter.Settings(name, Options));
            dc.Submit(pdf, Options, CancellationToken.None, file);
            using var result = new PdfPrintPages(File.ReadAllBytes(file), A4);
            Assert.Equal(2, result.Count);
            result.Render(1, ptr =>
            {
                var pixels = new int[2480 * 3508];
                Marshal.Copy(ptr, pixels, 0, pixels.Length);
                Assert.Contains(pixels, p => ((p >> 16) & 255) > (p & 255) + 80);
            });
        }
        finally { File.Delete(file); }
    }

    [Fact]
    public void ConfiguredQueueCanPrepareA4WithoutStartingAJob()
    {
        var name = Environment.GetEnvironmentVariable("OTP_TEST_A4_QUEUE");
        if (!OperatingSystem.IsWindows() || string.IsNullOrEmpty(name)) return;
        var provider = new WindowsPrintQueueProvider();
        DeviceAdapter? device = null;
        Assert.True(SpinWait.SpinUntil(() => (device = provider.Discover().FirstOrDefault(d => d.Name == name)) != null, 10000));
        Assert.IsType<WindowsPdfPrinter>(device!.Printer);
        using var dc = new WindowsPrintContext(WindowsPdfPrinter.Settings(name, Options));
        var original = dc.Layout(Options);
        var adjusted = dc.Layout(Options with { OffsetMm = (1, -1) });
        output.WriteLine($"{device.Name} {device.Status} {device.Protocol} A4 {original}, +1/-1 mm {adjusted}");
        Assert.True(adjusted.X > original.X && adjusted.Y < original.Y);
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static bool SupportsTestPaper(System.Drawing.Printing.PrinterSettings probe)
    {
        if (!probe.IsValid) return false;
        if (Options.Color && !probe.SupportsColor) return false;
        if (Options.Duplex && !probe.CanDuplex) return false;
        return probe.PaperSizes.Cast<System.Drawing.Printing.PaperSize>()
            .Any(p => p.Kind == System.Drawing.Printing.PaperKind.A4);
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static short PeekDevModeCopies(System.Drawing.Printing.PrinterSettings printer)
    {
        var mode = printer.GetHdevmode(printer.DefaultPageSettings);
        try
        {
            var ptr = Native.GlobalLock(mode);
            if (ptr == 0) throw new InvalidOperationException("GetHdevmode lock failed.");
            try { return Marshal.ReadInt16(ptr, 86); } // DEVMODE.dmCopies
            finally { Native.GlobalUnlock(mode); }
        }
        finally { Native.GlobalFree(mode); }
    }

    private static class Native
    {
        [DllImport("kernel32")] public static extern nint GlobalFree(nint handle);
        [DllImport("kernel32")] public static extern nint GlobalLock(nint handle);
        [DllImport("kernel32")] public static extern bool GlobalUnlock(nint handle);
    }
}
