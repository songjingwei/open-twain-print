using System.Runtime.CompilerServices;
using System.Text.Json;
using NAPS2.Images;
using NAPS2.Scan;
using NAPS2.Scan.Exceptions;
using static OpenTwainPrint.Core.JobRequestFields;

namespace OpenTwainPrint.Core;

internal sealed class Naps2ScannerAdapter : IScannerAdapter
{
    private readonly IScannerBackend _backend;
    private readonly ScanDevice _device;
    private readonly Dictionary<string, SourceCapabilities> _sources = new(StringComparer.Ordinal);

    public Naps2ScannerAdapter(IScannerBackend backend, DiscoveredScanner scanner)
    {
        _backend = backend;
        _device = scanner.Device;
        var caps = scanner.Capabilities;
        var ranges = _device.Driver == Driver.Escl ? scanner.EsclRanges : null;
        AddSource("flatbed", PaperSource.Flatbed, caps?.PaperSourceCaps?.SupportsFlatbed, caps?.FlatbedCaps,
            ranges?.GetValueOrDefault(PaperSource.Flatbed));
        AddSource("feeder", PaperSource.Feeder, caps?.PaperSourceCaps?.SupportsFeeder, caps?.FeederCaps,
            ranges?.GetValueOrDefault(PaperSource.Feeder));
        AddSource("duplex", PaperSource.Duplex, caps?.PaperSourceCaps?.SupportsDuplex, caps?.DuplexCaps,
            ranges?.GetValueOrDefault(PaperSource.Duplex));
        var sources = _sources.Select(entry => new ScanSourceCapabilities(entry.Key, entry.Value.Dpi,
            entry.Value.ColorModes, entry.Value.PaperSizes.Sizes.Select(s => s.Name).ToArray(), entry.Value.PaperSizes)).ToArray();
        var paperSizes = PaperSizeCatalog.Union(_sources.Values.Select(source => source.PaperSizes).ToArray());
        Capabilities = new DeviceCapabilities(
            sources.SelectMany(source => source.Dpi).Distinct().Order().ToArray(),
            sources.SelectMany(source => source.ColorModes).Distinct().ToArray(),
            sources.Select(source => source.PaperSource).ToArray(),
            paperSizes?.Sizes.Select(size => size.Name).ToArray() ?? [],
            sources.Length > 0 ? ["jpeg"] : [], [], 0, ScanSources: sources,
            JpegQualityRange: sources.Length > 0 ? new(1, 100) : null, ScanPaperSizes: paperSizes,
            ScanControls: sources.Length == 0 ? null : new(new(1, 1000), new(-1000, 1000), new(-1000, 1000),
                AutoDeskew: true, AutoCrop: true, SkipBlankPages: true));
    }

    public DeviceCapabilities Capabilities { get; }

    private void AddSource(string name, PaperSource source, bool? supportsSource, PerSourceCaps? caps,
        CustomPaperSizeRange? esclRange)
    {
        if (supportsSource == false || caps?.DpiCaps?.Values is not { } supportedDpi ||
            caps.BitDepthCaps is not { } bitDepth)
        {
            return;
        }

        var modes = new List<string>();
        if (bitDepth.SupportsGrayscale) modes.Add("grayscale");
        if (bitDepth.SupportsColor) modes.Add("color");
        if (bitDepth.SupportsBlackAndWhite) modes.Add("blackWhite");
        var dpi = supportedDpi.Where(IsSupportedDpi).Distinct().Order().ToArray();
        if (dpi.Length > 10)
        {
            var common = caps.DpiCaps.CommonValues!.Where(IsSupportedDpi).Distinct().Order().ToArray();
            dpi = common.Length > 0 ? common : [dpi[0]];
        }
        var sizes = PaperSizeCatalog.ForScanner(caps.PageSizeCaps, esclRange);
        if (dpi.Length > 0 && modes.Count > 0 && (sizes.Sizes.Length > 0 || sizes.CustomRanges.Length > 0))
        {
            _sources.Add(name, new SourceCapabilities(source, dpi, modes.ToArray(), sizes));
        }
    }

    private static bool IsSupportedDpi(int value) => value is >= 75 and <= 600;

    public void Validate(JsonElement request) => _ = ReadOptions(request);

    public async IAsyncEnumerable<byte[]> ScanAsync(JsonElement request,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var (options, limit) = ReadOptions(request);
        cancellationToken.ThrowIfCancellationRequested();
        await using var pages = _backend.ScanAsync(options, cancellationToken).GetAsyncEnumerator();
        var saved = 0;
        while (await ReadPageAsync(pages, options.Quality, cancellationToken).ConfigureAwait(false) is { } jpeg)
        {
            saved++;
            yield return jpeg;
            if (saved == limit) yield break;
        }
        if (saved == 0)
        {
            if (options.ExcludeBlankPages)
                throw new JobException(409, "scan.noPagesKept", "No images were returned with blank page filtering enabled.");
            throw options.PaperSource is PaperSource.Feeder or PaperSource.Duplex
                ? new JobException(409, JobErrorCodes.DeviceOutOfPaper, "The scanner feeder contains no pages.")
                : new JobException(500, JobErrorCodes.ScanFailed, "The scanner returned no image.");
        }
    }

    private static async ValueTask<byte[]?> ReadPageAsync(IAsyncEnumerator<IScannerPage> pages, int quality,
        CancellationToken cancellationToken)
    {
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!await pages.MoveNextAsync().ConfigureAwait(false))
            {
                cancellationToken.ThrowIfCancellationRequested();
                return null;
            }

            using var page = pages.Current;
            cancellationToken.ThrowIfCancellationRequested();
            var jpeg = page.EncodeJpeg(quality);
            cancellationToken.ThrowIfCancellationRequested();
            return jpeg;
        }
        catch (Exception ex) when (ex is not JobException)
        {
            cancellationToken.ThrowIfCancellationRequested();
            throw MapScanError(ex);
        }
    }

    internal static JobException MapScanError(Exception exception) => exception switch
    {
        DevicePaperJamException => new(409, JobErrorCodes.DevicePaperJam, "The scanner reported a paper jam."),
        DeviceFeederEmptyException => new(409, JobErrorCodes.DeviceOutOfPaper, "The scanner feeder contains no pages."),
        DeviceBusyException or DeviceWarmingUpException => new(409, JobErrorCodes.DeviceBusy, "The scanner is busy."),
        DeviceOfflineException or DeviceNotFoundException or DeviceCommunicationException or HttpRequestException =>
            new(409, JobErrorCodes.DeviceOffline, "The scanner is unavailable."),
        NoFeederSupportException or NoDuplexSupportException =>
            new(400, "device.capabilityMismatch", "The scanner does not support the requested paper source."),
        _ => new(500, JobErrorCodes.ScanFailed, "The scanner could not complete the scan."),
    };

    private (ScanOptions Options, int Limit) ReadOptions(JsonElement request)
    {
        var options = JobRequestFields.ReadOptions(request, "dpi", "colorMode", "paperSource", "pageSize", "format", "jpegQuality",
            "pageLimit", "brightness", "contrast", "autoDeskew", "autoCrop", "skipBlankPages");

        var sourceName = RequireString(options, "paperSource");
        var mode = RequireString(options, "colorMode");
        var dpi = RequireInt(options, "dpi");
        if (!Capabilities.Formats.Contains(RequireString(options, "format")) ||
            !_sources.TryGetValue(sourceName, out var source) || !source.Dpi.Contains(dpi) ||
            !source.ColorModes.Contains(mode, StringComparer.Ordinal))
        {
            throw Mismatch("The requested source, page size, format, DPI or color mode is unavailable on this scanner.");
        }
        var (name, size) = ReadScanSize(options, source.PaperSizes);
        if (size.WidthMm * dpi < 25.4 || size.HeightMm * dpi < 25.4)
            throw Invalid("Page dimensions must produce at least one pixel at the requested DPI.");
        var quality = RequireInt(options, "jpegQuality", 85);
        if (Capabilities.JpegQualityRange?.Contains(quality) != true)
        {
            throw Invalid("jpegQuality must be between 1 and 100.");
        }

        var controls = Capabilities.ScanControls!;
        var limit = ReadPageLimit(options, controls.PageLimit);
        return (new ScanOptions
        {
            Brightness = ReadAdjustment(options, "brightness", controls.Brightness!),
            Contrast = ReadAdjustment(options, "contrast", controls.Contrast!),
            BrightnessContrastAfterScan = true,
            AutoDeskew = OptionalFlag(options, "autoDeskew"),
            AutoCrop = OptionalFlag(options, "autoCrop"),
            ExcludeBlankPages = OptionalFlag(options, "skipBlankPages"),
            Driver = _device.Driver,
            Device = _device,
            PaperSource = source.Source,
            BitDepth = mode switch { "grayscale" => BitDepth.Grayscale, "blackWhite" => BitDepth.BlackAndWhite, _ => BitDepth.Color },
            PageSize = name is null
                ? new PageSize((decimal)size.WidthMm, (decimal)size.HeightMm, PageSizeUnit.Millimetre)
                : PaperSizeCatalog.Named(name),
            Dpi = dpi,
            Quality = quality,
            // NAPS2 1.6.1 requests PNG or PDF for eSCL when MaxQuality is enabled.
            MaxQuality = _device.Driver != Driver.Escl || mode == "blackWhite",
            UseNativeUI = false,
        }, limit);
    }

    private static JobException Mismatch(string message) => new(400, "device.capabilityMismatch", message);
    private sealed record SourceCapabilities(PaperSource Source, int[] Dpi, string[] ColorModes, PaperSizeCapabilities PaperSizes);
}
