using System.Drawing.Printing;
using System.Runtime.Versioning;
using System.Text.Json;

namespace OpenTwainPrint.Core;

[SupportedOSPlatform("windows")]
internal sealed class WindowsPdfPrinter(string name, string status, DeviceCapabilities caps) : IPrinterAdapter
{
    private const string DefaultTray = "default";
    internal const int CopiesMaxCeiling = short.MaxValue;

    private static readonly (PaperKind Kind, PaperSizeInfo Size)[] Supported =
    [
        (PaperKind.A4, new("A4", 210, 297)), (PaperKind.A3, new("A3", 297, 420)),
        (PaperKind.A5, new("A5", 148, 210)), (PaperKind.Letter, new("Letter", 215.9, 279.4))
    ];

    // Bound the 300 dpi BGRA render surface to roughly 144 MiB per page.
    private const int MaxWidthMm = 450, MaxHeightMm = 600;

    private static PaperSizeInfo Describe(PaperSize paper) =>
        Supported.FirstOrDefault(s => s.Kind == paper.Kind).Size ??
        new(paper.PaperName, Math.Round(paper.Width * 0.254, 2), Math.Round(paper.Height * 0.254, 2));

    internal static string[] NormalizePaperTrays(IEnumerable<string?> sourceNames)
    {
        var trays = new List<string> { DefaultTray };
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { DefaultTray };
        foreach (var raw in sourceNames)
        {
            var trimmed = raw?.Trim();
            if (!string.IsNullOrEmpty(trimmed) && seen.Add(trimmed))
                trays.Add(trimmed);
        }
        return trays.ToArray();
    }

    internal static DeviceAdapter Enable(DeviceAdapter queue)
    {
        try
        {
            var printer = new PrinterSettings { PrinterName = queue.Name };
            if (!printer.IsValid) return queue;
            var sizes = printer.PaperSizes.Cast<PaperSize>().Select(Describe)
                .Where(s => s.WidthMm is > 0 and <= MaxWidthMm && s.HeightMm <= MaxHeightMm && s.HeightMm >= s.WidthMm)
                .DistinctBy(s => (s.WidthMm, s.HeightMm)).ToArray();
            var ranges = WindowsQueuePaperSizes.PrintableRanges(queue).Select(r => r with
            {
                MaxWidthMm = Math.Min(r.MaxWidthMm, MaxWidthMm), MaxHeightMm = Math.Min(r.MaxHeightMm, MaxHeightMm)
            }).Where(r => r.MinWidthMm <= r.MaxWidthMm && r.MinHeightMm <= r.MaxHeightMm).ToArray();
            if (sizes.Length == 0 && ranges.Length == 0) return queue;
            var trays = NormalizePaperTrays(printer.PaperSources.Cast<PaperSource>().Select(s => s.SourceName));
            var caps = queue.Capabilities with
            {
                PaperTrays = trays,
                PrintPaperSizes = new(sizes, ranges, "driver"),
                PrintOptions = new(sizes.Select(p => new MediaSize(p.WidthMm, p.HeightMm)).ToArray(),
                    ["none", "fit"], new(1, ReportedCopiesMax(printer)), printer.CanDuplex ? [false, true] : [false],
                    printer.SupportsColor ? [true, false] : [false], new(-10, 10),
                    printer.CanDuplex ? ["longEdge", "shortEdge"] : [])
            };
            return queue with { DiscoveryOnly = false, Capabilities = caps, Printer = new WindowsPdfPrinter(queue.Name, queue.Status, caps) };
        }
        catch (Exception) { return queue; } // A driver failure must not hide the other queues.
    }

    public void Validate(JsonElement request)
    {
        var media = RequestValidation.GetPrintOptions(request, caps).MediaSize;
        if (media.WidthMm > media.HeightMm) throw JobRequestFields.Invalid("Use portrait paper dimensions.");
    }

    internal static int ReportedCopiesMax(PrinterSettings printer) => ReportedCopiesMax(printer.MaximumCopies);

    internal static int ReportedCopiesMax(int driverMax) =>
        driverMax < 1 ? 1 : Math.Min(driverMax, CopiesMaxCeiling);

    internal static PrinterSettings Settings(string name, PrintRequest options)
    {
        var printer = new PrinterSettings { PrinterName = name, PrintToFile = false };
        if (!printer.IsValid || (options.Duplex && !printer.CanDuplex) || (options.Color && !printer.SupportsColor) ||
            options.Copies < 1 || options.Copies > ReportedCopiesMax(printer))
            throw new JobException(409, "device.capabilityMismatch", "Printer settings changed.");
        printer.Copies = (short)options.Copies;
        var media = options.MediaSize;
        printer.Duplex = !options.Duplex ? Duplex.Simplex :
            options.DuplexEdge == "shortEdge" ? Duplex.Horizontal : Duplex.Vertical;
        var page = printer.DefaultPageSettings;
        page.PaperSize = printer.PaperSizes.Cast<PaperSize>().FirstOrDefault(p =>
        {
            var size = Describe(p);
            return size.WidthMm == media.WidthMm && size.HeightMm == media.HeightMm;
        }) ?? new PaperSize("Custom", (int)Math.Round(media.WidthMm / 0.254), (int)Math.Round(media.HeightMm / 0.254));
        if (!string.Equals(options.PaperTray, DefaultTray, StringComparison.OrdinalIgnoreCase))
        {
            var source = printer.PaperSources.Cast<PaperSource>()
                .FirstOrDefault(s => string.Equals(s.SourceName?.Trim(), options.PaperTray, StringComparison.OrdinalIgnoreCase))
                ?? throw new JobException(409, "device.capabilityMismatch", "Printer paper tray is not available.");
            page.PaperSource = source;
        }
        page.Landscape = false;
        page.Color = options.Color;
        return printer;
    }

    public Task PrintAsync(JsonElement request, string pdfPath, Func<string, Task> pauseAsync, CancellationToken cancellationToken)
    {
        var options = RequestValidation.GetPrintOptions(request, caps);
        if (status is "offline" or "error" or "paused")
            throw new JobException(409, status == "offline" ? JobErrorCodes.DeviceOffline : "print.queueUnavailable", "Check the Windows print queue.");
        using var pdf = new PdfPrintPages(File.ReadAllBytes(pdfPath), options.MediaSize, options.Scaling == "fit");
        using var output = new WindowsPrintContext(Settings(name, options));
        output.Submit(pdf, options, cancellationToken);
        return Task.CompletedTask;
    }
}
