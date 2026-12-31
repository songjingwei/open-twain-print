namespace OpenTwainPrint.Core;

public sealed class DeviceCatalog : IDeviceProvider
{
    private readonly IDeviceProvider[] _providers;
    private readonly Action<IDeviceProvider, Exception>? _onDiscoveryError;
    private readonly object _refreshGate = new();
    private Snapshot _snapshot;

    public DeviceCatalog(IEnumerable<IDeviceProvider> providers,
        Action<IDeviceProvider, Exception>? onDiscoveryError = null,
        IEnumerable<DeviceAdapter>? initialDevices = null)
    {
        _providers = providers.ToArray();
        _onDiscoveryError = onDiscoveryError;
        _snapshot = Snapshot.Create(initialDevices ?? []);
    }

    public IReadOnlyList<DeviceAdapter> GetDevices() => Volatile.Read(ref _snapshot).Devices;

    public DeviceAdapter? Find(string deviceId) => Volatile.Read(ref _snapshot).ById.GetValueOrDefault(deviceId);

    public IReadOnlyList<DeviceAdapter> Discover()
    {
        lock (_refreshGate)
        {
            return Refresh().Devices;
        }
    }

    private Snapshot Refresh()
    {
        var devices = new List<DeviceAdapter>();
        // Overlap the Bonjour response window with native driver discovery.
        var network = _providers.OfType<NetworkPrinterProvider>().FirstOrDefault();
        var browsing = network == null ? null : Task.Run(network.Discover);
        foreach (var provider in _providers)
        {
            try
            {
                if (provider != network) devices.AddRange(provider.Discover().ToArray());
            }
            catch (Exception ex)
            {
                _onDiscoveryError?.Invoke(provider, ex);
            }
        }

        if (network != null && browsing != null)
        {
            try { devices.AddRange(browsing.GetAwaiter().GetResult()); }
            catch (Exception ex) { _onDiscoveryError?.Invoke(network, ex); }
        }
        var snapshot = Snapshot.Create(GroupNetworkDevices(devices));
        Volatile.Write(ref _snapshot, snapshot);
        return snapshot;
    }

    // Group a single eSCL and IPP endpoint on the same host without merging
    // their IDs, capability sets or independent scan/print selections.
    internal static IEnumerable<DeviceAdapter> GroupNetworkDevices(List<DeviceAdapter> devices)
    {
        var groups = devices.Where(d => d.ScannerStatusEndpoint != null || d.Printer is NetworkPdfPrinter)
            .GroupBy(d => (d.ScannerStatusEndpoint ?? new Uri(d.QueuePort!)).IdnHost, StringComparer.OrdinalIgnoreCase);
        var related = new Dictionary<string, string>();
        foreach (var group in groups)
        {
            if (group.Count() != 2 || group.Count(d => d.ScannerStatusEndpoint != null) != 1) continue;
            var printer = group.Single(d => d.Printer is NetworkPdfPrinter);
            var scanner = group.Single(d => d.ScannerStatusEndpoint != null);
            related[scanner.DeviceId] = printer.DeviceId;
            related[printer.DeviceId] = scanner.DeviceId;
        }
        return devices.Select(d => related.TryGetValue(d.DeviceId, out var id) ? d with { RelatedDeviceId = id } : d);
    }

    private sealed record Snapshot(
        IReadOnlyList<DeviceAdapter> Devices,
        IReadOnlyDictionary<string, DeviceAdapter> ById)
    {
        public static Snapshot Create(IEnumerable<DeviceAdapter> discovered)
        {
            var devices = new List<DeviceAdapter>();
            var byId = new Dictionary<string, DeviceAdapter>(StringComparer.Ordinal);
            foreach (var device in discovered)
            {
                if (byId.TryAdd(device.DeviceId, device))
                {
                    devices.Add(device);
                }
            }

            return new Snapshot(devices.AsReadOnly(), byId);
        }
    }
}
