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
        PageLabel = job.PageCount > 0 ? $"{job.PageCount} 页" : "—";
        ErrorLabel = job.ErrorCode == "scan.noPagesKept"
            ? "开启空白页过滤后没有收到图像，请检查进纸情况或关闭过滤后再试。"
            : job.ErrorCode ?? "";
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
