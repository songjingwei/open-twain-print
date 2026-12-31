using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace OpenTwainPrint.Core;

internal sealed record NetworkPrinterProfile(Uri Endpoint, string Identity, string Name, string Status,
    DeviceCapabilities Capabilities, Dictionary<MediaSize, string> Media, bool HasSides, bool HasColorMode,
    bool HasScaling, string? Unavailable)
{
    private static readonly string[] Requested = [.. IppPrinterTelemetry.RequestedAttributes,
        "printer-uuid", "printer-name", "printer-make-and-model", "document-format-supported",
        "operations-supported", "media-supported", "media-size-supported", "sides-supported",
        "print-color-mode-supported", "copies-supported", "print-scaling-supported"];

    internal static async Task<NetworkPrinterProfile?> QueryAsync(Uri endpoint, CancellationToken token)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(3));
        try
        {
            var packet = IppAttributes.GetPrinterAttributes(endpoint, Requested);
            return Parse(endpoint, await IppTrays.SendAsync(endpoint, packet, null, timeout.Token));
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or OperationCanceledException or FormatException or OverflowException)
        {
            token.ThrowIfCancellationRequested();
            return null;
        }
    }

    internal static NetworkPrinterProfile? Parse(Uri endpoint, byte[] response)
    {
        if (!IppAttributes.TryRead(response, out var fields, Requested) || fields.Count == 0) return null;
        string[] Values(string key) => fields.Where(f => f.Name == key && f.Tag is 0x41 or 0x42 or 0x44 or 0x45 or 0x49 && f.Value.Length is > 0 and <= 255)
            .Select(f => IppAttributes.Text(f.Value).Trim()).Where(s => s.Length > 0 && !s.Any(char.IsControl)).Distinct().ToArray();
        var identity = Values("printer-uuid").FirstOrDefault() ?? "";
        var name = Values("printer-name").FirstOrDefault() ?? Values("printer-make-and-model").FirstOrDefault() ?? endpoint.Host;
        var ops = fields.Where(f => f.Name == "operations-supported" && f.Tag == 0x23)
            .Select(f => IppAttributes.Integer(f.Tag, f.Value)).ToHashSet();
        var sides = Values("sides-supported");
        var edges = new List<string>();
        if (sides.Contains("two-sided-long-edge")) edges.Add("longEdge");
        if (sides.Contains("two-sided-short-edge")) edges.Add("shortEdge");
        var modes = Values("print-color-mode-supported");
        var scaling = Values("print-scaling-supported");
        var copies = fields.FirstOrDefault(f => f.Name == "copies-supported" && f.Tag == 0x33 && f.Value.Length == 8).Value;
        var maxCopies = copies is null ? 1 : Math.Clamp(BinaryPrimitives.ReadInt32BigEndian(copies.AsSpan(4)), 1, 99);
        var sizes = IppPaperSizes.Parse(response)?.Sizes.Where(s => s.WidthMm is > 0 and <= 2000 && s.HeightMm is > 0 and <= 2000).ToArray() ?? [];
        var media = sizes.Select(s => new MediaSize(s.WidthMm, s.HeightMm)).Distinct().ToArray();
        var keywords = Values("media-supported").ToHashSet();
        var names = sizes.Where(s => keywords.Contains(s.Name)).GroupBy(s => new MediaSize(s.WidthMm, s.HeightMm))
            .ToDictionary(g => g.Key, g => g.First().Name);
        string[] trays = ["auto", .. Values("media-source-supported").Where(s => s != "auto" && s.Length <= 60 &&
            s.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_')).Select(s => "ipp:" + s)];
        var status = IppPrinterTelemetry.Parse(response, trays)?.Status ?? "unknown";
        var color = modes.Contains("color");
        var mono = modes.Contains("monochrome");
        bool[] colors = color && mono ? [false, true] : [color];
        string? reason = !Values("document-format-supported").Contains("application/pdf") ? "未声明支持 PDF 直印" :
            !ops.Contains(2) || !ops.Contains(4) ? "缺少 IPP 打印或校验能力" :
            !identity.StartsWith("urn:uuid:", StringComparison.OrdinalIgnoreCase) || identity.Length <= 9 ? "缺少设备标识" :
            media.Length == 0 ? "未报告可用纸型" :
            modes.Length > 0 && !color && !mono ? "无法确认颜色模式" :
            scaling.Length > 0 && !scaling.Contains("none") ? "不支持原尺寸打印" : null;
        var caps = new DeviceCapabilities([], [], [], [], [], trays, 50,
            PrintOptions: new(media, ["none"], new(1, maxCopies), edges.Count > 0 ? [false, true] : [false],
                colors, new(0,0), edges.ToArray()),
            PrintPaperSizes: new(sizes, [], "ipp"));
        return new(endpoint, identity, name, status, caps, names, sides.Length > 0, modes.Length > 0, scaling.Contains("none"), reason);
    }

    internal DeviceAdapter Device()
    {
        var id = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(Identity + "|" + Endpoint.AbsoluteUri)));
        var label = $"{Name} · {Endpoint.Scheme.ToUpperInvariant()} {Endpoint.Host}";
        if (Unavailable != null) label += $"（{Unavailable}）";
        return new DeviceAdapter("network-print-" + id, label, Status, false, Capabilities, null,
            Unavailable == null ? new NetworkPdfPrinter(this) : null, "network", Endpoint.Scheme,
            DriverName: "IPP", DiscoveryOnly: Unavailable != null, IsPrintQueue: true)
            { QueuePort = Endpoint.AbsoluteUri, PrintTracker = IppPrintJobTracker.Instance };
    }
}

internal sealed class NetworkPdfPrinter(NetworkPrinterProfile profile) : ITrackedPrinterAdapter
{
    public void Validate(JsonElement request) => RequestValidation.GetPrintOptions(request, profile.Capabilities);

    public Task PrintAsync(JsonElement request, string pdfPath, Func<string, Task> pauseAsync, CancellationToken token) =>
        Submit(request, pdfPath, null, token, null);

    public Task PrintAsync(JsonElement request, string pdfPath, Func<string, Task> pauseAsync,
        IProgress<JobProgress> progress, CancellationToken token, PrintExecutionContext tracking) =>
        Submit(request, pdfPath, progress, token, tracking);

    private async Task Submit(JsonElement request, string path, IProgress<JobProgress>? progress, CancellationToken token, PrintExecutionContext? tracking)
    {
        var current = await NetworkPrinterProfile.QueryAsync(profile.Endpoint, token)
            ?? throw new JobException(409, JobErrorCodes.DeviceOffline, "IPP printer unavailable.");
        if (current.Identity != profile.Identity || current.Unavailable != null)
            throw new JobException(409, "device.capabilityMismatch", "IPP printer changed. Refresh devices.");
        var options = RequestValidation.GetPrintOptions(request, current.Capabilities);
        MacPdfPrinter.ValidatePdfHeader(path);
        var data = await File.ReadAllBytesAsync(path, token);
        var name = tracking == null ? "OpenTwainPrint" : PrintJobIdentity.DocumentName(tracking.JobId);
        progress?.Report(new(JobProgressStages.Submitting, 0, null));
        var observation = await IppTrays.SubmitVerifiedAsync(profile.Endpoint, options, data, name, token, current);
        if (tracking != null) tracking.Observation = observation;
        progress?.Report(new(JobProgressStages.Submitted, 0, null));
    }
}
