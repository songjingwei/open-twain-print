namespace OpenTwainPrint.Core;

internal static class JobStatuses
{
    public const string Accepted = "accepted";
    public const string Running = "running";
    public const string Completed = "completed";
    public const string Cancelled = "cancelled";
    public const string Failed = "failed";
    public const string Paused = "paused";
    public const string Unknown = "unknown";
}

internal static class JobKinds
{
    public const string Scan = "scan";
    public const string Print = "print";

    public static bool IsKnown(string kind) =>
        kind is Scan or Print;
}

internal static class EventTypes
{
    public const string ScanPageCompleted = "scan.pageCompleted";
    public const string ScanJobStatusChanged = "scan.jobStatusChanged";
    public const string PrintJobStatusChanged = "print.jobStatusChanged";
    public const string ScanJobDeleted = "scan.jobDeleted";
    public const string PrintJobDeleted = "print.jobDeleted";
}
