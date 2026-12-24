using System.Globalization;
using System.Xml;
using System.Xml.Linq;
using NAPS2.Scan;

namespace OpenTwainPrint.Core;

// ScanController.GetCaps projects eSCL limits into a ScanArea and loses the minimum dimensions.
internal sealed class EsclPaperSizeReader
{
    private const int MaxBytes = 512 * 1024;
    private static readonly HttpClient Client = new(new SocketsHttpHandler
    {
        AllowAutoRedirect = false, UseCookies = false, UseProxy = false,
        MaxConnectionsPerServer = 2, PooledConnectionLifetime = TimeSpan.FromMinutes(2),
    }) { Timeout = TimeSpan.FromMilliseconds(800), MaxResponseContentBufferSize = MaxBytes };

    private readonly Dictionary<(string Id, Uri Endpoint), (DateTime Expires, Task<Dictionary<PaperSource, CustomPaperSizeRange>> Result)> _cache = [];

    // Called only for devices returned by NAPS2 discovery. Never resolve URLs from job input or response XML.
    public Task<Dictionary<PaperSource, CustomPaperSizeRange>> ReadAsync(ScanDevice device, CancellationToken token)
    {
        if (device.Driver != Driver.Escl || !Uri.TryCreate(device.ConnectionUri, UriKind.Absolute, out var root) ||
            root.Scheme is not ("http" or "https") || root.UserInfo.Length != 0 || root.Query.Length != 0 || root.Fragment.Length != 0)
            return Task.FromResult(new Dictionary<PaperSource, CustomPaperSizeRange>());

        var endpoint = new Uri(root.AbsoluteUri.TrimEnd('/') + "/ScannerCapabilities");
        var key = (device.ID, endpoint);
        lock (_cache)
        {
            var now = DateTime.UtcNow;
            if (_cache.TryGetValue(key, out var entry) && entry.Expires > now) return entry.Result;
            if (_cache.Count >= 64) _cache.Remove(_cache.MinBy(pair => pair.Value.Expires).Key);
            var result = FetchAsync(endpoint, token);
            _cache[key] = (now.AddMinutes(2), result);
            return result;
        }
    }

    private static async Task<Dictionary<PaperSource, CustomPaperSizeRange>> FetchAsync(Uri endpoint, CancellationToken token)
    {
        try
        {
            using var response = await Client.GetAsync(endpoint, token).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode) return [];
            using var stream = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
            using var reader = XmlReader.Create(stream, new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = MaxBytes,
            });
            return Parse(XDocument.Load(reader));
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or OperationCanceledException or XmlException)
        {
            return [];
        }
    }

    internal static Dictionary<PaperSource, CustomPaperSizeRange> Parse(XDocument document)
    {
        XNamespace scan = "http://schemas.hp.com/imaging/escl/2011/05/03";
        var root = document.Element(scan + "ScannerCapabilities");
        var ranges = new Dictionary<PaperSource, CustomPaperSizeRange>();
        Add(PaperSource.Flatbed, root?.Element(scan + "Platen")?.Element(scan + "PlatenInputCaps"));
        var adf = root?.Element(scan + "Adf");
        Add(PaperSource.Feeder, adf?.Element(scan + "AdfSimplexInputCaps"));
        Add(PaperSource.Duplex, adf?.Element(scan + "AdfDuplexInputCaps"));
        return ranges;

        void Add(PaperSource source, XElement? caps)
        {
            if (caps is null) return;
            double? Millimetres(string name)
            {
                var element = caps.Element(scan + name);
                if (element is null) return null;
                return int.TryParse(element.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var units) && units > 0
                    ? (double)(units * 25.4m / 300m) : -1;
            }
            var minWidth = Millimetres("MinWidth");
            var minHeight = Millimetres("MinHeight");
            if (Millimetres("MaxWidth") is not { } width || Millimetres("MaxHeight") is not { } height ||
                width <= 0 || height <= 0 || minWidth < 0 || minHeight < 0 || minWidth > width || minHeight > height) return;
            ranges[source] = new(width, height, minWidth, minHeight);
        }
    }
}
