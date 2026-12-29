using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace OpenTwainPrint.Core;

public sealed record PrintJobTracking(
    string JobId,
    string Source,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? ExternalJobId,
    string State,
    string[] Reasons,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] int? ImpressionsCompleted,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] int? ImpressionsTotal,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] int? SheetsCompleted,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] int? SheetsTotal,
    DateTimeOffset ObservedAt,
    bool Live);

internal static class PrintJobSources
{
    public const string Windows = "windows";
    public const string Ipp = "ipp";
    public const string Cups = "cups";
    public const string Mock = "mock";
    public const string None = "none";
}

internal static class PrintTrackingStates
{
    public const string Pending = "pending";
    public const string Processing = "processing";
    public const string Stopped = "stopped";
    public const string Completed = "completed";
    public const string Cancelled = "cancelled";
    public const string Aborted = "aborted";
    public const string Unknown = "unknown";
    public const string Unavailable = "unavailable";

    internal static bool IsTerminal(string state) =>
        state is Completed or Cancelled or Aborted;
}

internal sealed record PrintJobBinding(
    string JobId,
    string Source,
    string? ExternalJobId,
    string Binding,
    string? DeviceHint,
    DateTimeOffset BoundAt);

internal sealed record PrintJobSnapshot(
    string JobId,
    string Source,
    string? ExternalJobId,
    string State,
    string ReasonsJson,
    int? ImpressionsCompleted,
    int? ImpressionsTotal,
    int? SheetsCompleted,
    int? SheetsTotal,
    DateTimeOffset ObservedAt,
    int Live);

internal sealed record NativeJobObservation(
    string Source,
    string ExternalJobId,
    string Binding,
    string State,
    string[] Reasons,
    int? ImpressionsCompleted,
    int? ImpressionsTotal,
    int? SheetsCompleted,
    int? SheetsTotal,
    DateTimeOffset ObservedAt,
    bool Live);

internal interface IPrintJobTracker
{
    Task<NativeJobObservation?> QueryAsync(
        PrintJobBinding binding, DeviceAdapter? device, CancellationToken cancellationToken);
}

internal static class PrintJobIdentity
{
    internal static string DocumentName(string jobId) => "OTP-" + jobId;

    internal static bool MatchesDocument(string? documentName, string jobId) =>
        string.Equals(documentName, DocumentName(jobId), StringComparison.Ordinal);

    internal static string? ParseLpJobId(string stdout)
    {
        var match = Regex.Match(stdout, @"(?:request id is |^)([A-Za-z0-9._-]+-\d+)\b", RegexOptions.Multiline);
        return match.Success ? match.Groups[1].Value : null;
    }
}

internal static class WindowsJobStatusMap
{
    internal const int StatusPaused = 0x00000001;
    internal const int StatusError = 0x00000002;
    internal const int StatusDeleting = 0x00000004;
    internal const int StatusSpooling = 0x00000008;
    internal const int StatusPrinting = 0x00000010;
    internal const int StatusOffline = 0x00000020;
    internal const int StatusPaperout = 0x00000040;
    internal const int StatusPrinted = 0x00000080;
    internal const int StatusDeleted = 0x00000100;
    internal const int StatusBlocked = 0x00000200;
    internal const int StatusUserIntervention = 0x00000400;
    internal const int StatusRestart = 0x00000800;
    internal const int StatusComplete = 0x00001000;
    internal const int StatusRetained = 0x00002000;

    internal static (string State, string[] Reasons) Map(int status)
    {
        var reasons = new List<string>();
        if ((status & StatusError) != 0) reasons.Add("error");
        if ((status & StatusOffline) != 0) reasons.Add(DeviceTelemetryReasons.Offline);
        if ((status & StatusPaperout) != 0) reasons.Add(DeviceTelemetryReasons.MediaEmpty);
        if ((status & StatusUserIntervention) != 0) reasons.Add("user-intervention");
        if ((status & StatusBlocked) != 0) reasons.Add("blocked");
        if ((status & StatusPaused) != 0) reasons.Add(DeviceTelemetryReasons.Paused);
        if ((status & StatusDeleting) != 0) reasons.Add("deleting");
        if ((status & StatusDeleted) != 0) reasons.Add("deleted");
        if ((status & StatusPrinted) != 0) reasons.Add("spooled-complete");
        if ((status & StatusComplete) != 0) reasons.Add("queue-complete");

        if ((status & (StatusPaused | StatusOffline | StatusPaperout | StatusUserIntervention | StatusBlocked | StatusError)) != 0)
            return (PrintTrackingStates.Stopped, reasons.ToArray());
        if ((status & (StatusPrinting | StatusSpooling | StatusRestart)) != 0)
            return (PrintTrackingStates.Processing, reasons.ToArray());
        // PRINTED/COMPLETE are spooler release, not paper output. DELETING/DELETED may be normal cleanup.
        if ((status & (StatusPrinted | StatusComplete | StatusRetained | StatusDeleting | StatusDeleted)) != 0)
            return (PrintTrackingStates.Unknown, reasons.ToArray());
        return (PrintTrackingStates.Pending, reasons.ToArray());
    }
}

internal static class IppJobStatusMap
{
    internal const int Pending = 3;
    internal const int PendingHeld = 4;
    internal const int Processing = 5;
    internal const int ProcessingStopped = 6;
    internal const int Canceled = 7;
    internal const int Aborted = 8;
    internal const int Completed = 9;

    internal static string Map(int state) => state switch
    {
        Pending or PendingHeld => PrintTrackingStates.Pending,
        Processing => PrintTrackingStates.Processing,
        ProcessingStopped => PrintTrackingStates.Stopped,
        Canceled => PrintTrackingStates.Cancelled,
        Aborted => PrintTrackingStates.Aborted,
        Completed => PrintTrackingStates.Completed,
        _ => PrintTrackingStates.Unknown,
    };
}

internal static class PrintTrackingJson
{
    internal static string Reasons(string[] reasons) => JsonSerializer.Serialize(reasons);

    internal static string[] Reasons(string json)
    {
        try
        {
            return JsonSerializer.Deserialize<string[]>(json) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }
}
