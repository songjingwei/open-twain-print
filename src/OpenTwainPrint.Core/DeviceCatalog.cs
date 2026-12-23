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
        foreach (var provider in _providers)
        {
            try
            {
                devices.AddRange(provider.Discover().ToArray());
            }
            catch (Exception ex)
            {
                _onDiscoveryError?.Invoke(provider, ex);
            }
        }

        var snapshot = Snapshot.Create(devices);
        Volatile.Write(ref _snapshot, snapshot);
        return snapshot;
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
