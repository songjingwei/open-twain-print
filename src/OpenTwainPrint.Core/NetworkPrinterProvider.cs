using System.Collections.Concurrent;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace OpenTwainPrint.Core;

public sealed class NetworkPrinterProvider : IDeviceProvider
{
    private readonly string _file;
    private readonly object _gate = new();
    private readonly SemaphoreSlim _editing = new(1, 1);
    private readonly Dictionary<Uri, NetworkPrinterProfile> _confirmed = [];
    private DeviceAdapter[] _snapshot = [];
    private DateTimeOffset _nextBrowse;
    public static bool Supported => OperatingSystem.IsWindows() || OperatingSystem.IsMacOS();

    public NetworkPrinterProvider(string directory) => _file = Path.Combine(directory, "network-printers.txt");

    public string[] SavedAddresses()
    {
        lock (_gate)
        {
            if (!File.Exists(_file)) return [];
            return File.ReadLines(_file).Take(16).Select(NetworkPrinterDiscovery.ParseAddress).OfType<Uri>()
                .Select(u => u.AbsoluteUri).Distinct().ToArray();
        }
    }

    public async Task<string> ConfigureAsync(string address, bool remove, CancellationToken token)
    {
        if (!Supported) return "unsupported";
        if (NetworkPrinterDiscovery.ParseAddress(address) is not { } endpoint ||
            !remove && NetworkPrinterDiscovery.LocalAddresses().Contains(IPAddress.Parse(endpoint.IdnHost))) return "invalid";
        if (!await _editing.WaitAsync(0, token)) return "busy";
        try
        {
            var saved = SavedAddresses().ToList();
            NetworkPrinterProfile? profile = null;
            if (remove) saved.Remove(endpoint.AbsoluteUri);
            else
            {
                if (!saved.Contains(endpoint.AbsoluteUri) && saved.Count >= 16) return "limit";
                profile = await NetworkPrinterProfile.QueryAsync(endpoint, token);
                if (profile == null) return "unreachable";
                if (!saved.Contains(endpoint.AbsoluteUri)) saved.Add(endpoint.AbsoluteUri);
            }
            lock (_gate)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
                File.WriteAllLines(_file + ".tmp", saved);
                File.Move(_file + ".tmp", _file, true);
                if (profile != null) _confirmed[endpoint] = profile;
                else _confirmed.Remove(endpoint);
                _nextBrowse = default;
            }
            return profile?.Unavailable == null ? "ok" : "discoveryOnly";
        }
        finally { _editing.Release(); }
    }

    public DeviceAdapter? Find(string deviceId) => Volatile.Read(ref _snapshot).FirstOrDefault(d => d.DeviceId == deviceId);

    public IReadOnlyList<DeviceAdapter> Discover()
    {
        if (!Supported) return [];
        lock (_gate)
        {
            if (DateTimeOffset.UtcNow < _nextBrowse) return _snapshot;
            _nextBrowse = DateTimeOffset.UtcNow.AddSeconds(5);
        }
        var devices = DiscoverAsync().GetAwaiter().GetResult();
        Volatile.Write(ref _snapshot, devices);
        return devices;
    }

    private async Task<DeviceAdapter[]> DiscoverAsync()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var local = NetworkPrinterDiscovery.LocalAddresses();
        var saved = SavedAddresses().Select(s => new Uri(s)).Where(u => !local.Contains(IPAddress.Parse(u.IdnHost))).ToArray();
        var secureHosts = saved.Where(u => u.Scheme == "ipps").Select(u => u.Host).ToHashSet();
        var found = new ConcurrentDictionary<Uri, NetworkPrinterProfile>();
        lock (_gate)
        {
            foreach (var uri in saved) if (_confirmed.Remove(uri, out var confirmed)) found[uri] = confirmed;
        }
        using var slots = new SemaphoreSlim(6);
        async Task Probe(Uri uri)
        {
            if (found.ContainsKey(uri)) return;
            await slots.WaitAsync(timeout.Token);
            try
            {
                if (await NetworkPrinterProfile.QueryAsync(uri, timeout.Token) is { } profile) found[uri] = profile;
            }
            finally { slots.Release(); }
        }
        async Task Browse()
        {
            Uri[] announced;
            try { announced = await NetworkPrinterDiscovery.BrowseAsync(timeout.Token); }
            catch (Exception ex) when (ex is SocketException or NetworkInformationException or InvalidOperationException or IOException
                or ArgumentException or FormatException or UnauthorizedAccessException or PlatformNotSupportedException)
            {
                // A blocked multicast socket must not prevent manually configured IPP printers.
                return;
            }
            await Task.WhenAll(announced.Except(saved)
                .Where(uri => uri.Scheme == "ipps" || !secureHosts.Contains(uri.Host)).Select(Probe));
        }
        try { await Task.WhenAll(saved.Select(Probe).Append(Browse())); }
        catch (OperationCanceledException) when (timeout.IsCancellationRequested) { }
        return found.Values.OrderBy(p => p.Unavailable != null).ThenByDescending(p => p.Endpoint.Scheme == "ipps")
            .ThenBy(p => p.Endpoint.AbsoluteUri, StringComparer.Ordinal)
            .DistinctBy(p => (p.Endpoint.Host, p.Identity.Length == 0 ? p.Endpoint.AbsolutePath : p.Identity))
            .Select(p => p.Device()).OrderBy(d => d.Name).ToArray();
    }
}
