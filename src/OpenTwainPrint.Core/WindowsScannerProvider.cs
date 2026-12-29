using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Logging;
using NAPS2.Scan;

namespace OpenTwainPrint.Core;

public sealed class WindowsScannerProvider : IDeviceProvider
{
    private static readonly (Driver Driver, string Protocol)[] Protocols =
        [(Driver.Twain, "twain"), (Driver.Wia, "wia"), (Driver.Escl, "escl")];
    private readonly (string Protocol, BoundedDeviceDiscovery Discovery)[] _discoveries;
    private readonly Action<string, Exception>? _onError;

    public static bool IsSupported => OperatingSystem.IsWindows() && RuntimeInformation.ProcessArchitecture == Architecture.X64;

    public WindowsScannerProvider(ILogger<WindowsScannerProvider> logger) : this(
        IsSupported
            ? new Naps2ScannerBackend(logger)
            : null,
        TimeSpan.FromSeconds(4),
        (protocol, error) => logger.LogWarning(error, "Scanner discovery failed for {Protocol}", protocol))
    {
    }

    internal WindowsScannerProvider(IScannerBackend? backend, TimeSpan timeout, Action<string, Exception>? onError = null)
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
        return new DeviceAdapter($"win-scan-{protocol}-{identity}", scanner.Device.Name, "online", Mock: false,
            adapter.Capabilities, Scanner: adapter, Printer: null,
            ConnectionType: protocol == "escl" ? "network" : "unknown", Protocol: protocol,
            Manufacturer: metadata?.Manufacturer, Model: metadata?.Model)
        { ScannerStatusEndpoint = protocol == "escl" ? EsclScannerTelemetry.StatusEndpoint(scanner.Device) : null };
    }
}

internal sealed record DiscoveredScanner(ScanDevice Device, ScanCaps? Capabilities,
    IReadOnlyDictionary<PaperSource, CustomPaperSizeRange>? EsclRanges = null);

internal interface IScannerBackend
{
    Task<IReadOnlyList<DiscoveredScanner>> DiscoverAsync(Driver driver);
    IAsyncEnumerable<IScannerPage> ScanAsync(ScanOptions options, CancellationToken cancellationToken);
}

internal interface IScannerPage : IDisposable
{
    byte[] EncodeJpeg(int quality);
}
