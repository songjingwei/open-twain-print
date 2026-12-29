namespace OpenTwainPrint.Core;

internal static class JobProgressStages
{
    public const string Scanning = "scanning";
    public const string Rendering = "rendering";
    public const string Spooling = "spooling";
    public const string Submitting = "submitting";
    public const string Submitted = "submitted";
}

internal sealed class NullProgress : IProgress<JobProgress>
{
    internal static readonly NullProgress Instance = new();
    public void Report(JobProgress value) { }
}
