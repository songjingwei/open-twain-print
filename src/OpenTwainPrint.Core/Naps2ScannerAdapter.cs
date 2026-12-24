using System.Runtime.CompilerServices;
using System.Text.Json;
using NAPS2.Images;
using NAPS2.Scan;
using NAPS2.Scan.Exceptions;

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
        AddSource("flatbed", PaperSource.Flatbed, caps?.PaperSourceCaps?.SupportsFlatbed, caps?.FlatbedCaps);
        AddSource("feeder", PaperSource.Feeder, caps?.PaperSourceCaps?.SupportsFeeder, caps?.FeederCaps);
        var sources = _sources.Select(entry => new ScanSourceCapabilities(entry.Key, entry.Value.Dpi, entry.Value.ColorModes)).ToArray();
        Capabilities = new DeviceCapabilities(
            sources.SelectMany(source => source.Dpi).Distinct().Order().ToArray(),
            sources.SelectMany(source => source.ColorModes).Distinct().ToArray(),
            sources.Select(source => source.PaperSource).ToArray(),
            sources.Length > 0 ? ["A4"] : [], sources.Length > 0 ? ["jpeg"] : [], [], 0, ScanSources: sources);
    }

    public DeviceCapabilities Capabilities { get; }

    private void AddSource(string name, PaperSource source, bool? supportsSource, PerSourceCaps? caps)
    {
        if (supportsSource == false || caps?.DpiCaps?.Values is not { } supportedDpi ||
            caps.BitDepthCaps is not { } bitDepth || caps.PageSizeCaps?.Fits(PageSize.A4) == false)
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
        if (dpi.Length > 0 && modes.Count > 0)
        {
            _sources.Add(name, new SourceCapabilities(source, dpi, modes.ToArray()));
        }
    }

    private static bool IsSupportedDpi(int value) => value is >= 75 and <= 600;

    public void Validate(JsonElement request) => _ = ReadOptions(request);

    public async IAsyncEnumerable<byte[]> ScanAsync(JsonElement request,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var options = ReadOptions(request);
        cancellationToken.ThrowIfCancellationRequested();
        await using var pages = _backend.ScanAsync(options, cancellationToken).GetAsyncEnumerator();
        var receivedPage = false;
        while (await ReadPageAsync(pages, options.Quality, cancellationToken).ConfigureAwait(false) is { } jpeg)
        {
            receivedPage = true;
            yield return jpeg;
        }
        if (!receivedPage)
        {
            throw options.PaperSource == PaperSource.Feeder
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

    private ScanOptions ReadOptions(JsonElement request)
    {
        if (request.ValueKind != JsonValueKind.Object || !request.TryGetProperty("options", out var options) ||
            options.ValueKind != JsonValueKind.Object)
        {
            throw Invalid("Scan options are required.");
        }
        if (request.EnumerateObject().Any(property => property.Name is not ("deviceId" or "options")) ||
            options.EnumerateObject().Any(property => property.Name is not
                ("dpi" or "colorMode" or "paperSource" or "pageSize" or "format" or "jpegQuality")))
        {
            throw Invalid("Unsupported field in real scan request.");
        }
        if (!options.TryGetProperty("pageSize", out var pageSize) || pageSize.ValueKind != JsonValueKind.Object ||
            pageSize.EnumerateObject().Any(property => property.Name != "name"))
        {
            throw Invalid("pageSize must be an object containing a name.");
        }

        var sourceName = RequireString(options, "paperSource");
        var mode = RequireString(options, "colorMode");
        var dpi = ReadInt(options, "dpi");
        if (RequireString(options, "format") != "jpeg" || RequireString(pageSize, "name") != "A4")
        {
            throw Mismatch("Real scans support A4 and JPEG.");
        }
        if (!_sources.TryGetValue(sourceName, out var source) || !source.Dpi.Contains(dpi) ||
            !source.ColorModes.Contains(mode, StringComparer.Ordinal))
        {
            throw Mismatch("The requested paper source, DPI or color mode is unavailable on this scanner.");
        }
        var quality = ReadInt(options, "jpegQuality", 85);
        if (quality is < 1 or > 100)
        {
            throw Invalid("jpegQuality must be between 1 and 100.");
        }

        return new ScanOptions
        {
            Driver = _device.Driver,
            Device = _device,
            PaperSource = source.Source,
            BitDepth = mode switch { "grayscale" => BitDepth.Grayscale, "blackWhite" => BitDepth.BlackAndWhite, _ => BitDepth.Color },
            PageSize = PageSize.A4,
            Dpi = dpi,
            Quality = quality,
            MaxQuality = true,
            UseNativeUI = false,
        };
    }

    private static string RequireString(JsonElement obj, string name) =>
        obj.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String &&
        value.GetString() is { Length: > 0 } text ? text : throw Invalid($"{name} must be a string.");

    private static int ReadInt(JsonElement obj, string name, int? defaultValue = null)
    {
        if (!obj.TryGetProperty(name, out var value) && defaultValue is { } fallback)
        {
            return fallback;
        }
        return value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number)
            ? number : throw Invalid($"{name} must be an integer.");
    }

    private static JobException Invalid(string message) => new(400, "validation.invalidRequest", message);
    private static JobException Mismatch(string message) => new(400, "device.capabilityMismatch", message);
    private sealed record SourceCapabilities(PaperSource Source, int[] Dpi, string[] ColorModes);
}
