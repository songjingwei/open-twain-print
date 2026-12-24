using System.Text.Json;

namespace OpenTwainPrint.Core;

public sealed record ScanSourceCapabilities(string PaperSource, int[] Dpi, string[] ColorModes);

public sealed record DeviceCapabilities(
    int[] Dpi,
    string[] ColorModes,
    string[] PaperSources,
    string[] PageSizes,
    string[] Formats,
    string[] PaperTrays,
    int MaxPages,
    string[]? MockScanScenarios = null,
    string[]? MockPrintScenarios = null,
    ScanSourceCapabilities[]? ScanSources = null);

public sealed record DeviceAdapter(
    string DeviceId,
    string Name,
    string Status,
    bool Mock,
    DeviceCapabilities Capabilities,
    IScannerAdapter? Scanner,
    IPrinterAdapter? Printer,
    string? ConnectionType = null,
    string? Protocol = null,
    string? Manufacturer = null,
    string? Model = null,
    string? DriverName = null,
    bool DiscoveryOnly = false,
    bool IsPrintQueue = false);

public interface IDeviceProvider
{
    IReadOnlyList<DeviceAdapter> Discover();
    DeviceAdapter? Find(string deviceId);
}

public interface IScannerAdapter
{
    void Validate(JsonElement request);
    IAsyncEnumerable<byte[]> ScanAsync(JsonElement request, CancellationToken cancellationToken);
}

public interface IPrinterAdapter
{
    void Validate(JsonElement request);
    Task PrintAsync(
        JsonElement request,
        string pdfPath,
        Func<string, Task> pauseAsync,
        CancellationToken cancellationToken);
}

public static class JobErrorCodes
{
    public const string DeviceBusy = "device.busy";
    public const string DevicePaperJam = "device.paperJam";
    public const string DeviceOffline = "device.offline";
    public const string DeviceDiscoveryOnly = "device.discoveryOnly";
    public const string DeviceOutOfPaper = "device.outOfPaper";
    public const string ScanFailed = "scan.failed";
    public const string PrintOutcomeUnknown = "print.outcomeUnknown";
}
