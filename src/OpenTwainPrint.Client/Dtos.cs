using System.Text.Json.Serialization;

namespace OpenTwainPrint.Client;

public enum JobKind
{
    Scan,
    Print,
}

public static class JobKinds
{
    public const string Scan = "scan";
    public const string Print = "print";

    public static string ToWire(JobKind kind) => kind switch
    {
        JobKind.Scan => Scan,
        JobKind.Print => Print,
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };

    public static JobKind Parse(string? value) => value switch
    {
        Scan => JobKind.Scan,
        Print => JobKind.Print,
        _ => throw new ArgumentOutOfRangeException(nameof(value), value, "kind must be scan or print."),
    };
}

public static class JobStatuses
{
    public const string Accepted = "accepted";
    public const string Running = "running";
    public const string Paused = "paused";
    public const string Completed = "completed";
    public const string Cancelled = "cancelled";
    public const string Failed = "failed";
    public const string Unknown = "unknown";
}

public static class JobEventTypes
{
    public const string ScanPageCompleted = "scan.pageCompleted";
    public const string ScanJobStatusChanged = "scan.jobStatusChanged";
    public const string PrintJobStatusChanged = "print.jobStatusChanged";
    public const string ScanJobDeleted = "scan.jobDeleted";
    public const string PrintJobDeleted = "print.jobDeleted";
}

public sealed class JobProgressDto
{
    public required string Stage { get; init; }
    public int Current { get; init; }
    /// <summary>Unknown totals serialize as JSON <c>null</c>, matching the Agent; do not treat missing as 0.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.Never)]
    public int? Total { get; init; }
}

public sealed class JobDto
{
    public required string JobId { get; init; }
    public string? Kind { get; init; }
    public required string DeviceId { get; init; }
    public required string Status { get; init; }
    public long Revision { get; init; }
    public int PageCount { get; init; }
    public DateTimeOffset CreatedAt { get; init; }
    public string? ErrorCode { get; init; }
    public JobProgressDto? Progress { get; init; }
}

public sealed class ScanPageDto
{
    public required string PageId { get; init; }
    public int Sequence { get; init; }
}

public sealed class JobEvent
{
    public required string Type { get; init; }
    public required string JobId { get; init; }
    public long Revision { get; init; }
    public string? PageId { get; init; }
    public int? Sequence { get; init; }
    public DateTimeOffset? OccurredAt { get; init; }
}

public sealed class DeviceTrayTelemetryDto
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public bool? HasPaper { get; init; }
    public double? Level { get; init; }
    public double? Capacity { get; init; }
}

public sealed class DeviceSupplyTelemetryDto
{
    public required string Name { get; init; }
    public double? Percent { get; init; }
}

public static class PrintTrackingSources
{
    public const string Windows = "windows";
    public const string Ipp = "ipp";
    public const string Cups = "cups";
    public const string Mock = "mock";
    public const string None = "none";
}

public static class PrintTrackingStates
{
    public const string Pending = "pending";
    public const string Processing = "processing";
    public const string Stopped = "stopped";
    public const string Completed = "completed";
    public const string Cancelled = "cancelled";
    public const string Aborted = "aborted";
    public const string Unknown = "unknown";
    public const string Unavailable = "unavailable";
}

public sealed class PrintTrackingDto
{
    public required string JobId { get; init; }
    public required string Source { get; init; }
    public string? ExternalJobId { get; init; }
    public required string State { get; init; }
    public string[] Reasons { get; init; } = [];
    [JsonIgnore(Condition = JsonIgnoreCondition.Never)]
    public int? ImpressionsCompleted { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.Never)]
    public int? ImpressionsTotal { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.Never)]
    public int? SheetsCompleted { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.Never)]
    public int? SheetsTotal { get; init; }
    public DateTimeOffset ObservedAt { get; init; }
    public bool Live { get; init; }
}

public sealed class DeviceTelemetryDto
{
    public DateTimeOffset ObservedAt { get; init; }
    public string Source { get; init; } = "";
    public bool Live { get; init; }
    public string[] Reasons { get; init; } = [];
    public int? QueueDepth { get; init; }
    public int? LocalQueueDepth { get; init; }
    public bool? FeederHasPaper { get; init; }
    public bool? AcceptingJobs { get; init; }
    public DeviceTrayTelemetryDto[] Trays { get; init; } = [];
    public DeviceSupplyTelemetryDto[] Supplies { get; init; } = [];
}

public sealed class DeviceDto
{
    public required string DeviceId { get; init; }
    public required string Name { get; init; }
    public required string Status { get; init; }
    public bool Mock { get; init; }
    public bool? CanScan { get; init; }
    public bool? CanPrint { get; init; }
    public string? ConnectionType { get; init; }
    public string? Protocol { get; init; }
    public string? Manufacturer { get; init; }
    public string? Model { get; init; }
    public string? DriverName { get; init; }
    public bool? DiscoveryOnly { get; init; }
    public DeviceTelemetryDto? Telemetry { get; init; }
}

public sealed class PaperSizeInfo
{
    public required string Name { get; init; }
    public double WidthMm { get; init; }
    public double HeightMm { get; init; }
}

public sealed class CustomPaperSizeRange
{
    public double MaxWidthMm { get; init; }
    public double MaxHeightMm { get; init; }
    public double? MinWidthMm { get; init; }
    public double? MinHeightMm { get; init; }
    public double? StepWidthMm { get; init; }
    public double? StepHeightMm { get; init; }
}

public sealed class PaperSizeCapabilities
{
    public PaperSizeInfo[] Sizes { get; init; } = [];
    public CustomPaperSizeRange[] CustomRanges { get; init; } = [];
    public string Source { get; init; } = "";
    public PaperSizeCapabilities[]? Sources { get; init; }
}

public sealed class ScanSourceCapabilities
{
    public required string PaperSource { get; init; }
    public int[] Dpi { get; init; } = [];
    public string[] ColorModes { get; init; } = [];
    public string[]? PageSizes { get; init; }
    public PaperSizeCapabilities? PaperSizes { get; init; }
}

public sealed class CapabilityRange
{
    public int Min { get; init; }
    public int Max { get; init; }
}

public sealed class PrintMediaSize
{
    public double WidthMm { get; init; }
    public double HeightMm { get; init; }
}

public sealed class PrintOffsetMm
{
    public double X { get; init; }
    public double Y { get; init; }
}

public sealed class PrintCapabilities
{
    public PrintMediaSize[] MediaSizes { get; init; } = [];
    public string[] ScalingModes { get; init; } = [];
    public CapabilityRange Copies { get; init; } = new();
    public string[]? DuplexEdges { get; init; }
    public bool[] Duplex { get; init; } = [];
    public bool[] Color { get; init; } = [];
    public CapabilityRange OffsetMm { get; init; } = new();
}

public sealed class ScanControls
{
    public required CapabilityRange PageLimit { get; init; }
    public CapabilityRange? Brightness { get; init; }
    public CapabilityRange? Contrast { get; init; }
    public bool AutoDeskew { get; init; }
    public bool AutoCrop { get; init; }
    public bool SkipBlankPages { get; init; }
}

public sealed class CapabilitiesDto
{
    public int[] Dpi { get; init; } = [];
    public string[] ColorModes { get; init; } = [];
    public string[] PaperSources { get; init; } = [];
    public string[] PageSizes { get; init; } = [];
    public string[] Formats { get; init; } = [];
    public PaperSizeCapabilities? ScanPaperSizes { get; init; }
    public PaperSizeCapabilities? PrintPaperSizes { get; init; }
    public CapabilityRange? JpegQualityRange { get; init; }
    public string[]? PaperTrays { get; init; }
    public PrintCapabilities? PrintOptions { get; init; }
    public ScanControls? ScanControls { get; init; }
    public int? MaxPages { get; init; }
    public ScanSourceCapabilities[]? ScanSources { get; init; }
}

public sealed class HealthDto
{
    public required string Status { get; init; }
    public string? Mode { get; init; }
}

public sealed class VersionDto
{
    public required string Version { get; init; }
    public string? Platform { get; init; }
    public string? Flavor { get; init; }
}

public sealed class AppUpdateCheckDto
{
    public required string CurrentVersion { get; init; }
    public string? LatestVersion { get; init; }
    public bool UpdateAvailable { get; init; }
    public bool BusyBlocked { get; init; }
    public string? Platform { get; init; }
    public string? Flavor { get; init; }
    public string? AssetName { get; init; }
    public string? AssetUrl { get; init; }
    public string? Sha256 { get; init; }
    public string? ReleaseUrl { get; init; }
    public string? Notes { get; init; }
    public bool Prerelease { get; init; }
    public required string Status { get; init; }
}

public sealed class AppUpdateApplyDto
{
    public bool Started { get; init; }
    public required string Status { get; init; }
    public string? Path { get; init; }
}

public sealed class ScanPageSize
{
    public string? Name { get; init; }
    public double? WidthMm { get; init; }
    public double? HeightMm { get; init; }

    public static implicit operator ScanPageSize(string name) => new() { Name = name };
}

public sealed class ScanOptions
{
    public string? DeviceId { get; init; }
    public int? Dpi { get; init; }
    public string? ColorMode { get; init; }
    public string? PaperSource { get; init; }
    public ScanPageSize? PageSize { get; init; }
    public string? Format { get; init; }
    public int? PageLimit { get; init; }
    public int? Brightness { get; init; }
    public int? Contrast { get; init; }
    public bool? AutoDeskew { get; init; }
    public bool? AutoCrop { get; init; }
    public bool? SkipBlankPages { get; init; }
    public int? JpegQuality { get; init; }
}

public sealed class PrintOptions
{
    public string? DeviceId { get; init; }
    public string? PaperTray { get; init; }
    public PrintMediaSize? MediaSize { get; init; }
    public string? Scaling { get; init; }
    public PrintOffsetMm? OffsetMm { get; init; }
    public int? Copies { get; init; }
    public string? DuplexEdge { get; init; }
    public bool? Duplex { get; init; }
    public bool? Color { get; init; }
}

public sealed class ErrorBody
{
    public string Code { get; init; } = "";
    public string Message { get; init; } = "";
}

public sealed class ErrorEnvelope
{
    public ErrorBody Error { get; init; } = new();
}

[JsonConverter(typeof(JsonStringEnumConverter<WatchState>))]
public enum WatchState
{
    Connecting,
    Connected,
    Degraded,
    Disconnected,
}
