using System.Text.Json.Serialization;

namespace OpenTwainPrint.Core;

public sealed record DeviceTrayTelemetry(
    string Id,
    string Name,
    bool? HasPaper,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? Level = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? Capacity = null);

public sealed record DeviceSupplyTelemetry(string Name,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] int? Percent);

public sealed record DeviceTelemetry(
    DateTimeOffset ObservedAt,
    string Source,
    bool Live,
    string[] Reasons,
    DeviceTrayTelemetry[] Trays,
    DeviceSupplyTelemetry[] Supplies,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? QueueDepth = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? FeederHasPaper = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? AcceptingJobs = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? LocalQueueDepth = null);

public sealed record DeviceLiveSnapshot(string Status, DeviceTelemetry Telemetry);
