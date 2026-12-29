using OpenTwainPrint.Client;
using OpenTwainPrint.Desktop.Services;

namespace OpenTwainPrint.Desktop.ViewModels;

public sealed class JobRow
{
    public JobRow(JobDto job)
    {
        Job = job;
        KindLabel = job.Kind == JobKinds.Print ? "打印" : "扫描";
        StatusLabel = UiText.JobStatus(job.Status);
        CreatedLabel = job.CreatedAt.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss");
        var progress = DeviceStatusText.JobProgressLine(job);
        PageLabel = string.IsNullOrEmpty(progress)
            ? (job.PageCount > 0 ? $"{job.PageCount} 页" : "—")
            : progress;
        ErrorLabel = DeviceStatusText.JobErrorLabel(job);
        CanCancel = UiText.IsActive(job.Status);
        CanDelete = UiText.IsTerminal(job.Status);
        CanResume = job.Kind == JobKinds.Print && job.Status == JobStatuses.Paused;
        IsUnknown = job.Status == JobStatuses.Unknown;
    }

    public JobDto Job { get; }
    public string JobId => Job.JobId;
    public string KindLabel { get; }
    public string StatusLabel { get; }
    public string CreatedLabel { get; }
    public string PageLabel { get; }
    public string ErrorLabel { get; }
    public bool CanCancel { get; }
    public bool CanDelete { get; }
    public bool CanResume { get; }
    public bool IsUnknown { get; }
    public string Summary => $"{KindLabel} {StatusLabel} · {CreatedLabel}";
}
