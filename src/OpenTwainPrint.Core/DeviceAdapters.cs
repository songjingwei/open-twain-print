using System.Text.Json;
using System.Text.Json.Serialization;

namespace OpenTwainPrint.Core;

public sealed record PaperSizeInfo(string Name, double WidthMm, double HeightMm);

public sealed record CustomPaperSizeRange(
    double MaxWidthMm, double MaxHeightMm,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double? MinWidthMm = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double? MinHeightMm = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double? StepWidthMm = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double? StepHeightMm = null)
{
    internal bool Contains(MediaSize size) =>
        FitsAxis(size.WidthMm, MinWidthMm ?? 0, MaxWidthMm, StepWidthMm) &&
        FitsAxis(size.HeightMm, MinHeightMm ?? 0, MaxHeightMm, StepHeightMm);

    private static bool FitsAxis(double value, double min, double max, double? step)
    {
        if (!double.IsFinite(value) || value <= 0 || value < min || value > max) return false;
        if (step is not { } increment) return true;
        if (!double.IsFinite(increment) || increment <= 0) return false;
        var count = Math.Round((value - min) / increment);
        var aligned = Math.FusedMultiplyAdd(count, increment, min);
        // Allow only rounding at the scale of the represented millimetre value.
        return double.IsFinite(aligned) && Math.Abs(value - aligned) <= 2 * (value - Math.BitDecrement(value));
    }
}

public sealed record PaperSizeCapabilities(PaperSizeInfo[] Sizes, CustomPaperSizeRange[] CustomRanges, string Source)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public PaperSizeCapabilities[]? Sources { get; init; }
}

public sealed record ScanSourceCapabilities(string PaperSource, int[] Dpi, string[] ColorModes, string[]? PageSizes = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] PaperSizeCapabilities? PaperSizes = null);

public sealed record CapabilityRange(int Min, int Max)
{
    public bool Contains(double value) => value >= Min && value <= Max;
}

public sealed record MediaSize(double WidthMm, double HeightMm);

public sealed record PrintOptionCapabilities(
    MediaSize[] MediaSizes,
    string[] ScalingModes,
    CapabilityRange Copies,
    bool[] Duplex,
    bool[] Color,
    CapabilityRange OffsetMm,
    string[]? DuplexEdges = null);

public sealed record ScanControls(CapabilityRange PageLimit, CapabilityRange? Brightness = null,
    CapabilityRange? Contrast = null, bool AutoDeskew = false, bool AutoCrop = false, bool SkipBlankPages = false);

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
    ScanSourceCapabilities[]? ScanSources = null,
    CapabilityRange? JpegQualityRange = null,
    PrintOptionCapabilities? PrintOptions = null,
    PaperSizeCapabilities? ScanPaperSizes = null,
    PaperSizeCapabilities? PrintPaperSizes = null,
    ScanControls? ScanControls = null);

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
    bool IsPrintQueue = false)
{
    // Spooler lookup only. Never include the port in the public device DTO.
    internal string? QueuePort { get; init; }
    public string? RelatedDeviceId { get; init; }
    internal Uri? ScannerStatusEndpoint { get; init; }
    internal MockDeviceState? MockState { get; init; }
    internal IPrintJobTracker? PrintTracker { get; init; }
}

internal sealed class PrintExecutionContext
{
    public PrintExecutionContext(string jobId) => JobId = jobId;
    public string JobId { get; }
    public NativeJobObservation? Observation { get; set; }
}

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

    Task PrintAsync(JsonElement request, string pdfPath, Func<string, Task> pauseAsync,
        IProgress<JobProgress> progress, CancellationToken cancellationToken)
    {
        progress.Report(new(JobProgressStages.Submitting, 0, null));
        return PrintAsync(request, pdfPath, pauseAsync, cancellationToken);
    }
}

internal interface ITrackedPrinterAdapter : IPrinterAdapter
{
    Task PrintAsync(
        JsonElement request,
        string pdfPath,
        Func<string, Task> pauseAsync,
        IProgress<JobProgress> progress,
        CancellationToken cancellationToken,
        PrintExecutionContext tracking);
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
