using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Logging;
using NAPS2.Scan;

namespace OpenTwainPrint.Core;

public sealed class MacScannerProvider : IDeviceProvider
{
    private static readonly (Driver Driver, string Protocol)[] Protocols =
        [(Driver.Escl, "escl")];
    private readonly (string Protocol, BoundedDeviceDiscovery Discovery)[] _discoveries;
    private readonly Action<string, Exception>? _onError;

    public static bool IsSupported => OperatingSystem.IsMacOS();

    public MacScannerProvider(ILogger<MacScannerProvider> logger) : this(
        IsSupported
            ? new Naps2ScannerBackend(logger)
            : null,
        TimeSpan.FromSeconds(4),
        (protocol, error) => logger.LogWarning(error, "macOS scanner discovery failed for {Protocol}", protocol))
    {
    }

    internal MacScannerProvider(IScannerBackend? backend, TimeSpan timeout, Action<string, Exception>? onError = null)
    {
        _onError = onError;
        _discoveries = backend is null ? [] : Protocols.Select(protocol =>
            (protocol.Protocol, new BoundedDeviceDiscovery(async () =>
            {
                var scanners = await backend.DiscoverAsync(protocol.Driver).ConfigureAwait(false);
                return scanners.Where(scanner => scanner.Device.Driver == protocol.Driver &&
                                                  !string.IsNullOrWhiteSpace(scanner.Device.ID))
                    .Select(scanner => MapDevice(backend, protocol.Protocol, scanner))
                    .DistinctBy(device => device.DeviceId, StringComparer.Ordinal)
                    .ToArray();
            }, timeout))).ToArray();
    }

    public IReadOnlyList<DeviceAdapter> Discover()
    {
        var results = Task.WhenAll(_discoveries.Select(entry => DiscoverProtocolAsync(entry.Protocol, entry.Discovery)))
            .GetAwaiter().GetResult();
        return results.SelectMany(devices => devices).ToArray();
    }

    public DeviceAdapter? Find(string deviceId) => Discover().FirstOrDefault(device => device.DeviceId == deviceId);

    private async Task<IReadOnlyList<DeviceAdapter>> DiscoverProtocolAsync(string protocol, BoundedDeviceDiscovery discovery)
    {
        try
        {
            return await discovery.DiscoverAsync().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _onError?.Invoke(protocol, ex);
            return [];
        }
    }

    private static DeviceAdapter MapDevice(IScannerBackend backend, string protocol, DiscoveredScanner scanner)
    {
        var identity = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(scanner.Device.ID)));
        var adapter = new Naps2ScannerAdapter(backend, scanner);
        var metadata = scanner.Capabilities?.MetadataCaps;
        return new DeviceAdapter($"mac-scan-{protocol}-{identity}", scanner.Device.Name, "online", Mock: false,
            adapter.Capabilities, Scanner: adapter, Printer: null,
            ConnectionType: protocol == "escl" ? "network" : "unknown", Protocol: protocol,
            Manufacturer: metadata?.Manufacturer, Model: metadata?.Model)
        { ScannerStatusEndpoint = protocol == "escl" ? EsclScannerTelemetry.StatusEndpoint(scanner.Device) : null };
    }
}
