using System.Drawing.Printing;
using SkiaSharp;
using System.Runtime.Versioning;
using System.Text.Json;

namespace OpenTwainPrint.Core;

[SupportedOSPlatform("windows")]
internal sealed class WindowsPdfPrinter(string name, string status, DeviceCapabilities caps, string? port = null) : ITrackedPrinterAdapter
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

    internal static string[] NormalizePaperTrays(IEnumerable<string?> sourceNames) => PaperTrays.Normalize(sourceNames);

    private volatile IppTrays? _ipp;
    public DeviceCapabilities CurrentCapabilities => _ipp is { } ipp ? caps with
    {
        PaperTrays = [caps.PaperTrays[0], .. ipp.Sources.Select(s => "ipp:" + s), .. caps.PaperTrays.Skip(1)]
    } : caps;

    internal async Task<DeviceCapabilities> LoadTraysAsync(CancellationToken token)
    {
        // Prefer native control when the queue already exposes physical drawers.
        if (caps.PaperTrays.Skip(1).All(PaperTrays.IsManual))
        {
            var discovered = await IppTrays.DiscoverAsync(port, token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            _ipp = discovered;
        }
        return CurrentCapabilities;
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
            var sources = printer.PaperSources.Cast<PaperSource>().ToArray();
            var auto = sources.FirstOrDefault(s => s.RawKind == 7) ?? sources.FirstOrDefault(s => s.RawKind == 15);
            var trays = PaperTrays.Normalize(sources.Select(s => s.SourceName), auto?.SourceName?.Trim());
            var caps = queue.Capabilities with
            {
                PaperTrays = trays,
                PrintPaperSizes = new(sizes, ranges, "driver"),
                PrintOptions = new(sizes.Select(p => new MediaSize(p.WidthMm, p.HeightMm)).ToArray(),
                    ["none", "fit"], new(1, ReportedCopiesMax(printer)), printer.CanDuplex ? [false, true] : [false],
                    printer.SupportsColor ? [true, false] : [false], new(-10, 10),
                    printer.CanDuplex ? ["longEdge", "shortEdge"] : [])
            };
            return queue with
            {
                DiscoveryOnly = false,
                Capabilities = caps,
                Printer = new WindowsPdfPrinter(queue.Name, queue.Status, caps, queue.QueuePort),
                PrintTracker = PrintJobTrackerRouter.Windows
            };
        }
        catch (Exception) { return queue; } // A driver failure must not hide the other queues.
    }

    public void Validate(JsonElement request)
    {
        var media = RequestValidation.GetPrintOptions(request, CurrentCapabilities).MediaSize;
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

    public Task PrintAsync(JsonElement request, string pdfPath, Func<string, Task> pauseAsync, CancellationToken cancellationToken) =>
        PrintAsync(request, pdfPath, pauseAsync, NullProgress.Instance, cancellationToken);

    public Task PrintAsync(JsonElement request, string pdfPath, Func<string, Task> pauseAsync,
        IProgress<JobProgress> progress, CancellationToken cancellationToken) =>
        PrintCoreAsync(request, pdfPath, pauseAsync, progress, cancellationToken, null);

    public Task PrintAsync(JsonElement request, string pdfPath, Func<string, Task> pauseAsync,
        IProgress<JobProgress> progress, CancellationToken cancellationToken, PrintExecutionContext tracking) =>
        PrintCoreAsync(request, pdfPath, pauseAsync, progress, cancellationToken, tracking);

    private Task PrintCoreAsync(JsonElement request, string pdfPath, Func<string, Task> pauseAsync,
        IProgress<JobProgress> progress, CancellationToken cancellationToken, PrintExecutionContext? tracking)
    {
        var ipp = _ipp;
        var options = RequestValidation.GetPrintOptions(request, CurrentCapabilities);
        if (status is "offline" or "error" or "paused")
            throw new JobException(409, status == "offline" ? JobErrorCodes.DeviceOffline : "print.queueUnavailable", "Check the Windows print queue.");
        var data = File.ReadAllBytes(pdfPath);
        using var pdf = new PdfPrintPages(data, options.MediaSize, options.Scaling == "fit");
        var documentName = tracking is null ? "OpenTwainPrint" : PrintJobIdentity.DocumentName(tracking.JobId);
        if (options.PaperTray.StartsWith("ipp:", StringComparison.Ordinal))
        {
            if (ipp == null || !ipp.Sources.Contains(options.PaperTray[4..]))
                throw new JobException(409, "device.capabilityMismatch", "Refresh printer trays.");
            if (options.Scaling == "fit" || options.OffsetMm != (0, 0))
            {
                progress.Report(new(JobProgressStages.Rendering, 0, pdf.Count));
                data = RenderForIpp(pdf, options, progress, cancellationToken);
            }
            progress.Report(new(JobProgressStages.Submitting, 0, null));
            return MarkIppSubmittedAsync(ipp, options, data, progress, pdf.Count, tracking, documentName, cancellationToken);
        }
        progress.Report(new(JobProgressStages.Spooling, 0, pdf.Count));
        using var output = new WindowsPrintContext(Settings(name, options));
        var spoolerId = output.Submit(pdf, options, progress, cancellationToken, documentName: documentName);
        if (tracking is not null && spoolerId > 0)
        {
            tracking.Observation = new NativeJobObservation(
                PrintJobSources.Windows, spoolerId.ToString(), documentName, PrintTrackingStates.Unknown,
                ["submitted"], null, pdf.Count, null, null, DateTimeOffset.UtcNow, Live: false);
        }
        progress.Report(new(JobProgressStages.Submitted, pdf.Count, pdf.Count));
        return Task.CompletedTask;
    }

    private async Task MarkIppSubmittedAsync(IppTrays ipp, PrintRequest options, byte[] data,
        IProgress<JobProgress> progress, int pages, PrintExecutionContext? tracking, string documentName, CancellationToken token)
    {
        var observation = await ipp.SubmitAsync(port, options, data, documentName, token).ConfigureAwait(false);
        if (tracking is not null && observation is not null)
            tracking.Observation = observation with { Binding = documentName };
        progress.Report(new(JobProgressStages.Submitted, pages, pages));
    }

    internal static byte[] RenderForIpp(PdfPrintPages pdf, PrintRequest options, CancellationToken token) =>
        RenderForIpp(pdf, options, NullProgress.Instance, token);

    internal static byte[] RenderForIpp(PdfPrintPages pdf, PrintRequest options, IProgress<JobProgress> progress, CancellationToken token)
    {
        const float points = 72f / 25.4f;
        var width = (float)options.MediaSize.WidthMm * points;
        var height = (float)options.MediaSize.HeightMm * points;
        using var buffer = new MemoryStream();
        using var document = SKDocument.CreatePdf(buffer);
        for (var i = 0; i < pdf.Count; i++)
        {
            token.ThrowIfCancellationRequested();
            var canvas = document.BeginPage(width, height);
            pdf.Render(i, pixels =>
            {
                var info = new SKImageInfo(pdf.Width, pdf.Height, SKColorType.Bgra8888, SKAlphaType.Opaque);
                using var image = SKImage.FromPixelCopy(info, pixels, info.RowBytes);
                canvas.DrawImage(image, SKRect.Create((float)options.OffsetMm.X * points, (float)options.OffsetMm.Y * points, width, height), SKSamplingOptions.Default);
            });
            document.EndPage();
            progress.Report(new(JobProgressStages.Rendering, i + 1, pdf.Count));
        }
        document.Close();
        return buffer.ToArray();
    }
}
