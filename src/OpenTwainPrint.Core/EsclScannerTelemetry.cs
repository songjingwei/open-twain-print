using System.Xml;
using System.Xml.Linq;
using NAPS2.Scan;

namespace OpenTwainPrint.Core;

internal static class EsclScannerTelemetry
{
    private const int MaxBytes = 256 * 1024;
    private static readonly XNamespace Scan = "http://schemas.hp.com/imaging/escl/2011/05/03";
    private static readonly XNamespace Pwg = "http://www.pwg.org/schemas/2010/12/sm";
    private static readonly HttpClient Client = new(new SocketsHttpHandler
    {
        AllowAutoRedirect = false, UseCookies = false, UseProxy = false,
        MaxConnectionsPerServer = 2, ConnectTimeout = TimeSpan.FromSeconds(1),
    }) { Timeout = TimeSpan.FromSeconds(2), MaxResponseContentBufferSize = MaxBytes };

    internal static Uri? StatusEndpoint(ScanDevice device) =>
        device.Driver == Driver.Escl ? StatusEndpoint(device.ConnectionUri) : null;

    internal static Uri? StatusEndpoint(string? connectionUri)
    {
        if (!Uri.TryCreate(connectionUri, UriKind.Absolute, out var root) ||
            root.Scheme is not ("http" or "https") || root.UserInfo.Length != 0 || root.Query.Length != 0 ||
            root.Fragment.Length != 0) return null;
        return new Uri(root.AbsoluteUri.TrimEnd('/') + "/ScannerStatus");
    }

    internal static async Task<DeviceLiveSnapshot?> ReadAsync(Uri endpoint, CancellationToken token)
    {
        try
        {
            using var response = await Client.GetAsync(endpoint, token).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode) return null;
            await using var stream = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
            using var reader = XmlReader.Create(stream, new XmlReaderSettings
            {
                Async = true, DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = MaxBytes,
            });
            return Parse(await XDocument.LoadAsync(reader, LoadOptions.None, token).ConfigureAwait(false));
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or OperationCanceledException or XmlException)
        {
            return null;
        }
    }

    internal static DeviceLiveSnapshot? Parse(XDocument document)
    {
        var root = document.Element(Scan + "ScannerStatus");
        if (root is null) return null;

        var state = root.Element(Pwg + "State")?.Value.Trim();
        var adf = root.Element(Scan + "AdfState")?.Value.Trim();
        var reasons = new List<string>();
        foreach (var container in root.Elements().Where(e => e.Name == Pwg + "StateReasons" || e.Name == Scan + "StateReasons"))
        {
            foreach (var reason in container.Elements().Where(e => e.Name == Pwg + "StateReason" || e.Name == Scan + "StateReason"))
                AddReason(reason.Value.Trim());
        }

        bool? feeder = adf switch
        {
            "ScannerAdfLoaded" or "ScannerAdfDuplexPageReady" => true,
            "ScannerAdfEmpty" => false,
            _ => null,
        };
        if (!string.IsNullOrEmpty(adf)) AddReason(adf);
        var mapped = DeviceTelemetryReasons.Distinct(reasons);
        var status = state switch
        {
            "Idle" => "online",
            "Processing" or "Testing" => "busy",
            "Stopped" => "error",
            _ => "unknown",
        };
        if (mapped.Contains(DeviceTelemetryReasons.Offline)) status = "offline";
        else if (mapped.Contains(DeviceTelemetryReasons.MediaJam) || mapped.Contains(DeviceTelemetryReasons.DoorOpen) ||
            mapped.Contains(DeviceTelemetryReasons.CoverOpen)) status = "error";
        else if (mapped.Contains(DeviceTelemetryReasons.ScannerAdfProcessing) && status is "online" or "unknown") status = "busy";
        if (string.IsNullOrEmpty(state) && mapped.Length == 0 && feeder is null) return null;

        return new(status, new(DateTimeOffset.UtcNow, DeviceTelemetrySources.Escl, true, mapped, [], [], FeederHasPaper: feeder));

        void AddReason(string reason)
        {
            var keyword = reason switch
            {
                "ScannerAdfLoaded" or "ScannerAdfDuplexPageReady" => DeviceTelemetryReasons.ScannerAdfLoaded,
                "ScannerAdfEmpty" => DeviceTelemetryReasons.ScannerAdfEmpty,
                "ScannerAdfProcessing" => DeviceTelemetryReasons.ScannerAdfProcessing,
                "ScannerAdfJam" => DeviceTelemetryReasons.ScannerAdfJam,
                "ScannerAdfMisfed" => DeviceTelemetryReasons.ScannerAdfMisfed,
                "ScannerAdfDoorOpen" or "ScannerAdfCoverOpen" => DeviceTelemetryReasons.DoorOpen,
                _ => string.Concat(reason.Select((c, i) => i > 0 && char.IsAsciiLetterUpper(c) &&
                    char.IsAsciiLetterLower(reason[i - 1]) ? $"-{c}" : c.ToString())),
            };
            reasons.Add(keyword);
            if (keyword is DeviceTelemetryReasons.ScannerAdfJam or DeviceTelemetryReasons.ScannerAdfMisfed)
                reasons.Add(DeviceTelemetryReasons.MediaJam);
        }
    }
}
