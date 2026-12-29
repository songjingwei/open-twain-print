using System.Text.Json.Serialization;
using OpenTwainPrint.Core;

namespace OpenTwainPrint.Agent;

[JsonSerializable(typeof(Job))]
[JsonSerializable(typeof(Job[]))]
[JsonSerializable(typeof(Page))]
[JsonSerializable(typeof(Page[]))]
[JsonSerializable(typeof(DeviceDto))]
[JsonSerializable(typeof(DeviceDto[]))]
[JsonSerializable(typeof(DeviceTelemetry))]
[JsonSerializable(typeof(DeviceTrayTelemetry))]
[JsonSerializable(typeof(DeviceSupplyTelemetry))]
[JsonSerializable(typeof(JobProgress))]
[JsonSerializable(typeof(PrintJobTracking))]
[JsonSerializable(typeof(CapabilitiesDto))]
[JsonSerializable(typeof(HealthDto))]
[JsonSerializable(typeof(VersionDto))]
[JsonSerializable(typeof(AppUpdateCheck))]
[JsonSerializable(typeof(AppUpdateApply))]
[JsonSerializable(typeof(ErrorEnvelope))]
[JsonSerializable(typeof(ErrorBody))]
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
internal partial class OtpJsonContext : JsonSerializerContext;
