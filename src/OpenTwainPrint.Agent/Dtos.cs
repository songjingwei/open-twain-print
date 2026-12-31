using System.Text.Json.Serialization;
using OpenTwainPrint.Core;

namespace OpenTwainPrint.Agent;

public sealed record DeviceDto(
    string DeviceId,
    string Name,
    string Status,
    bool Mock,
    bool CanScan,
    bool CanPrint,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? ConnectionType = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Protocol = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Manufacturer = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Model = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? DriverName = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? DiscoveryOnly = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] DeviceTelemetry? Telemetry = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? RelatedDeviceId = null);

public sealed record CapabilitiesDto(
    int[] Dpi,
    string[] ColorModes,
    string[] PaperSources,
    string[] PageSizes,
    string[] Formats,
    string[] PaperTrays,
    int MaxPages,
    string[]? MockScanScenarios = null,
    string[]? MockPrintScenarios = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ScanSourceCapabilities[]? ScanSources = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] CapabilityRange? JpegQualityRange = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] PrintOptionCapabilities? PrintOptions = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] PaperSizeCapabilities? ScanPaperSizes = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] PaperSizeCapabilities? PrintPaperSizes = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ScanControls? ScanControls = null);

public sealed record HealthDto(string Status, string Mode);

public sealed record VersionDto(string Version, string Platform, string Flavor);

public sealed record ErrorBody(string Code, string Message);

public sealed record ErrorEnvelope(ErrorBody Error);
