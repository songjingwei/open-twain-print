using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace OpenTwainPrint.Core;

public sealed class MacPrintQueueProvider : IDeviceProvider
{
    private readonly BoundedDeviceDiscovery? _discovery;

    public static bool IsSupported => OperatingSystem.IsMacOS();

    public MacPrintQueueProvider() : this(
        IsSupported ? ReadInstalledQueues : null, TimeSpan.FromSeconds(4))
    {
    }

    internal MacPrintQueueProvider(Func<IReadOnlyList<DeviceAdapter>>? enumerate, TimeSpan discoveryTimeout)
    {
        if (enumerate is not null)
        {
            _discovery = new BoundedDeviceDiscovery(() => Task.FromResult(enumerate()), discoveryTimeout);
        }
    }

    public IReadOnlyList<DeviceAdapter> Discover() =>
        _discovery is null ? [] : _discovery.DiscoverAsync().GetAwaiter().GetResult();

    public DeviceAdapter? Find(string deviceId) =>
        Discover().FirstOrDefault(device => device.DeviceId == deviceId);

    private static IReadOnlyList<DeviceAdapter> ReadInstalledQueues()
    {
        var statusOutput = RunCommand("lpstat", ["-p"], TimeSpan.FromSeconds(2));
        if (statusOutput is null) return [];

        var queues = ParseLpstatP(statusOutput);
        if (queues.Count == 0) return [];

        var uriOutput = RunCommand("lpstat", ["-v"], TimeSpan.FromSeconds(2)) ?? string.Empty;
        var uris = ParseLpstatV(uriOutput);

        var devices = new List<DeviceAdapter>(queues.Count);
        foreach (var (name, status, _) in queues)
        {
            uris.TryGetValue(name, out var uri);
            var device = MapQueue(name, uri, status);
            if (device.ConnectionType is "network" or "usb")
            {
                var optionsOutput = RunCommand("lpoptions", ["-p", name, "-l"], TimeSpan.FromSeconds(2));
                var parsed = ParseLpoptions(optionsOutput ?? string.Empty);
                device = MacPdfPrinter.Enable(device, parsed);
            }
            devices.Add(device);
        }

        return devices.OrderBy(d => d.Name, StringComparer.OrdinalIgnoreCase).ToArray();
    }

    internal static DeviceAdapter MapQueue(string name, string? uri, string status)
    {
        var identity = SHA256.HashData(Encoding.UTF8.GetBytes(name.ToUpperInvariant()));
        var (connectionType, protocol) = GetConnection(uri ?? string.Empty);
        return new DeviceAdapter(
            $"mac-print-{Convert.ToHexStringLower(identity)}",
            name,
            status,
            Mock: false,
            Capabilities: new([], [], [], [], [], [], 0),
            Scanner: null,
            Printer: null,
            ConnectionType: connectionType,
            Protocol: protocol,
            DriverName: "CUPS",
            DiscoveryOnly: true,
            IsPrintQueue: true)
        { QueuePort = uri };
    }

    internal static List<(string Name, string Status, string[] Reasons)> ParseLpstatP(string output)
    {
        var results = new List<(string, string, string[])>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var rawLine in output.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            var line = rawLine.Trim();
            if (!line.StartsWith("printer ", StringComparison.OrdinalIgnoreCase))
                continue;
            var rest = line["printer ".Length..].TrimStart();
            var spaceIdx = rest.IndexOf(' ');
            if (spaceIdx <= 0) continue;
            var name = rest[..spaceIdx].Trim();
            if (string.IsNullOrEmpty(name) || !seen.Add(name)) continue;

            var detail = rest[(spaceIdx + 1)..];
            var status = detail.StartsWith("disabled", StringComparison.OrdinalIgnoreCase) ? "paused"
                : detail.StartsWith("now printing", StringComparison.OrdinalIgnoreCase) ? "busy"
                : detail.StartsWith("is idle", StringComparison.OrdinalIgnoreCase) ? "online"
                : "unknown";
            results.Add((name, status, status == "paused" ? [DeviceTelemetryReasons.Paused] : []));
        }
        return results;
    }

    internal static DeviceLiveSnapshot? ReadLive(string name)
    {
        var output = RunCommand("lpstat", ["-l", "-p", name], TimeSpan.FromMilliseconds(750));
        return output is null ? null : ParseLive(name, output);
    }

    internal static DeviceLiveSnapshot? ParseLive(string name, string output)
    {
        var queue = ParseLpstatP(output).FirstOrDefault(q => q.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        if (queue.Name is null) return null;
        var alerts = output.Split('\n').Select(line => line.Trim())
            .Where(line => line.StartsWith("Alerts:", StringComparison.OrdinalIgnoreCase))
            .SelectMany(line => line["Alerts:".Length..].Split([',', ' ', '\t'], StringSplitOptions.RemoveEmptyEntries));
        var reasons = queue.Reasons.Concat(alerts.Select(IppPrinterTelemetry.PublicReason))
            .Where(reason => reason.Length > 0).Distinct(StringComparer.Ordinal).ToArray();
        var status = reasons.Contains(DeviceTelemetryReasons.Offline) ? "offline" : queue.Status;
        return new(status, new(DateTimeOffset.UtcNow, DeviceTelemetrySources.Cups, true, reasons, [], []));
    }

    internal static Dictionary<string, string> ParseLpstatV(string output)
    {
        var results = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var rawLine in output.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            var line = rawLine.Trim();
            if (!line.StartsWith("device for ", StringComparison.OrdinalIgnoreCase))
                continue;
            var rest = line["device for ".Length..];
            var colonIdx = rest.IndexOf(':');
            if (colonIdx <= 0) continue;
            var name = rest[..colonIdx].Trim();
            var uri = rest[(colonIdx + 1)..].Trim();
            if (!string.IsNullOrEmpty(name) && !string.IsNullOrEmpty(uri))
                results[name] = uri;
        }
        return results;
    }

    internal static (string Type, string? Protocol) GetConnection(string uri)
    {
        if (string.IsNullOrWhiteSpace(uri))
            return ("unknown", null);
        if (uri.StartsWith("usb://", StringComparison.OrdinalIgnoreCase))
            return ("usb", "usb");
        if (uri.StartsWith("ipps://", StringComparison.OrdinalIgnoreCase))
            return ("network", "ipps");
        if (uri.StartsWith("ipp://", StringComparison.OrdinalIgnoreCase))
            return ("network", "ipp");
        if (uri.StartsWith("dnssd://", StringComparison.OrdinalIgnoreCase) ||
            uri.StartsWith("mdns://", StringComparison.OrdinalIgnoreCase))
        {
            if (uri.Contains("_ipps.", StringComparison.OrdinalIgnoreCase))
                return ("network", "ipps");
            if (uri.Contains("_ipp.", StringComparison.OrdinalIgnoreCase))
                return ("network", "ipp");
            return ("network", "dnssd");
        }
        if (uri.StartsWith("smb://", StringComparison.OrdinalIgnoreCase))
            return ("network", "smb");
        if (uri.StartsWith("socket://", StringComparison.OrdinalIgnoreCase))
            return ("network", "socket");
        if (uri.StartsWith("lpd://", StringComparison.OrdinalIgnoreCase))
            return ("network", "lpd");
        if (uri.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
            uri.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            return ("network", "http");
        if (uri.StartsWith("cups-pdf:", StringComparison.OrdinalIgnoreCase) ||
            uri.StartsWith("file:", StringComparison.OrdinalIgnoreCase) ||
            uri.StartsWith("null:", StringComparison.OrdinalIgnoreCase) ||
            uri.StartsWith("pdf:", StringComparison.OrdinalIgnoreCase))
            return ("virtual", null);
        return ("unknown", null);
    }

    internal static CupsPrinterOptions ParseLpoptions(string output)
    {
        var mediaTokens = new Dictionary<string, (PaperSizeInfo Info, string CupsToken)>(StringComparer.OrdinalIgnoreCase);
        var trays = new List<string> { "default" };
        var traySeen = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "default" };
        var trayTokenMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var edges = new HashSet<string>();
        var supportsColor = false;
        var supportsGray = false;
        string? colorOptionKey = null;
        string? colorValue = null;
        string? grayValue = null;

        foreach (var rawLine in output.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            var colonIdx = rawLine.IndexOf(':');
            if (colonIdx <= 0) continue;

            var keyPart = rawLine[..colonIdx].Trim();
            var slashIdx = keyPart.IndexOf('/');
            var key = (slashIdx > 0 ? keyPart[..slashIdx] : keyPart).Trim();
            var values = rawLine[(colonIdx + 1)..]
                .Split(' ', StringSplitOptions.RemoveEmptyEntries)
                .Select(v => v.TrimStart('*'))
                .Where(v => v.Length > 0)
                .ToArray();
            if (values.Length == 0) continue;

            if (key.Equals("PageSize", StringComparison.OrdinalIgnoreCase) ||
                key.Equals("media", StringComparison.OrdinalIgnoreCase))
            {
                foreach (var token in values)
                {
                    if (TryMapCupsPaperSize(token, out var info))
                    {
                        var sizeKey = $"{info.WidthMm.ToString(CultureInfo.InvariantCulture)}x{info.HeightMm.ToString(CultureInfo.InvariantCulture)}";
                        mediaTokens.TryAdd(sizeKey, (info, token));
                    }
                }
            }
            else if (key.Equals("InputSlot", StringComparison.OrdinalIgnoreCase) ||
                     key.Equals("MediaSource", StringComparison.OrdinalIgnoreCase))
            {
                foreach (var token in values)
                {
                    if (traySeen.Add(token))
                    {
                        trays.Add(token);
                        trayTokenMap[token] = token;
                    }
                }
            }
            else if (key.Equals("Duplex", StringComparison.OrdinalIgnoreCase) ||
                     key.Equals("sides", StringComparison.OrdinalIgnoreCase))
            {
                foreach (var value in values)
                {
                    switch (value.ToLowerInvariant())
                    {
                        case "duplexnotumble": case "two-sided-long-edge": edges.Add("longEdge"); break;
                        case "duplextumble": case "two-sided-short-edge": edges.Add("shortEdge"); break;
                    }
                }
            }
            else if (key.Equals("ColorModel", StringComparison.OrdinalIgnoreCase) ||
                     key.Equals("ColorMode", StringComparison.OrdinalIgnoreCase) ||
                     key.Equals("print-color-mode", StringComparison.OrdinalIgnoreCase))
            {
                colorOptionKey ??= key;
                foreach (var v in values)
                {
                    if (colorValue is null && (
                        v.Equals("RGB", StringComparison.OrdinalIgnoreCase) ||
                        v.Equals("sRGB", StringComparison.OrdinalIgnoreCase) ||
                        v.Equals("CMYK", StringComparison.OrdinalIgnoreCase) ||
                        v.Equals("Color", StringComparison.OrdinalIgnoreCase)))
                    {
                        supportsColor = true;
                        colorValue = v;
                    }
                    else if (grayValue is null && (
                        v.Contains("Gray", StringComparison.OrdinalIgnoreCase) ||
                        v.Contains("Mono", StringComparison.OrdinalIgnoreCase) ||
                        v.Equals("Black", StringComparison.OrdinalIgnoreCase)))
                    {
                        supportsGray = true;
                        grayValue = v;
                    }
                }
            }
        }

        if (mediaTokens.Count == 0)
        {
            mediaTokens["210x297"] = (new PaperSizeInfo("A4", 210, 297), "A4");
            mediaTokens["215.9x279.4"] = (new PaperSizeInfo("Letter", 215.9, 279.4), "Letter");
        }

        var colorModes = (supportsColor, supportsGray) switch
        {
            (true, true) => new[] { true, false },
            (true, false) => new[] { true },
            (false, true) => new[] { false },
            _ => new[] { true, false }
        };

        return new CupsPrinterOptions(
            mediaTokens.Values.Select(v => v.Info).ToArray(),
            mediaTokens.ToDictionary(kv => kv.Key, kv => kv.Value.CupsToken, StringComparer.OrdinalIgnoreCase),
            PaperTrays.Normalize(trays),
            trayTokenMap,
            edges.Count > 0,
            colorModes,
            colorOptionKey,
            colorValue,
            grayValue, edges.Order().ToArray());
    }

    internal static bool TryMapCupsPaperSize(string token, out PaperSizeInfo info)
    {
        var normalized = token.Trim();
        switch (normalized.ToUpperInvariant())
        {
            case "A4":
            case "ISO_A4_210X297MM":
                info = new("A4", 210, 297);
                return true;
            case "A3":
            case "ISO_A3_297X420MM":
                info = new("A3", 297, 420);
                return true;
            case "A5":
            case "ISO_A5_148X210MM":
                info = new("A5", 148, 210);
                return true;
            case "LETTER":
            case "NA_LETTER_8.5X11IN":
                info = new("Letter", 215.9, 279.4);
                return true;
            case "LEGAL":
            case "NA_LEGAL_8.5X14IN":
                info = new("Legal", 215.9, 355.6);
                return true;
            case "B5":
            case "JIS_B5_182X257MM":
                info = new("JIS B5", 182, 257);
                return true;
            case "B4":
            case "JIS_B4_257X364MM":
                info = new("JIS B4", 257, 364);
                return true;
            default:
                info = default!;
                return false;
        }
    }

    internal static string? RunCommand(string fileName, IReadOnlyList<string> args, TimeSpan timeout)
    {
        var startInfo = new ProcessStartInfo(fileName)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        startInfo.Environment["LC_ALL"] = "C";
        startInfo.Environment["LANG"] = "C";
        foreach (var arg in args)
            startInfo.ArgumentList.Add(arg);

        try
        {
            using var process = Process.Start(startInfo);
            if (process is null) return null;
            var stdoutTask = process.StandardOutput.ReadToEndAsync();
            var stderrTask = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit((int)timeout.TotalMilliseconds))
            {
                try { process.Kill(entireProcessTree: true); } catch { /* ignore */ }
                return null;
            }
            Task.WaitAll([stdoutTask, stderrTask], TimeSpan.FromSeconds(1));
            return process.ExitCode == 0 ? stdoutTask.Result : null;
        }
        catch
        {
            return null;
        }
    }
}

internal sealed record CupsPrinterOptions(
    PaperSizeInfo[] Sizes,
    Dictionary<string, string> MediaTokenBySizeKey,
    string[] PaperTrays,
    Dictionary<string, string> TrayTokenByName,
    bool CanDuplex,
    bool[] ColorModes,
    string? ColorOptionKey,
    string? ColorValue,
    string? GrayValue,
    string[]? DuplexEdges = null);
