using CommunityToolkit.Mvvm.ComponentModel;
using OpenTwainPrint.Client;
using OpenTwainPrint.Desktop.Services;

namespace OpenTwainPrint.Desktop.ViewModels;

public sealed class JobRow : ObservableObject
{
    private readonly string _pageLabel;
    private PrintTrackingDto? _tracking;
    private bool _trackingOpen;
    private bool _trackingFailed;

    public JobRow(JobDto job, PrintTrackingDto? tracking = null, bool trackingOpen = false)
    {
        Job = job;
        KindLabel = job.Kind == JobKinds.Print ? "打印" : "扫描";
        CreatedLabel = job.CreatedAt.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss");
        var progress = DeviceStatusText.JobProgressLine(job);
        _pageLabel = string.IsNullOrEmpty(progress) ? (job.PageCount > 0 ? $"{job.PageCount} 页" : "—") : progress;
        ErrorLabel = DeviceStatusText.JobErrorLabel(job);
        CanCancel = UiText.IsActive(job.Status);
        CanDelete = UiText.IsTerminal(job.Status);
        CanResume = job.Kind == JobKinds.Print && job.Status == JobStatuses.Paused;
        CanTrack = job.Kind == JobKinds.Print;
        IsUnknown = job.Status == JobStatuses.Unknown;
        SetTracking(tracking, trackingOpen, false);
    }

    public JobDto Job { get; }
    public string JobId => Job.JobId;
    public string KindLabel { get; }
    public string StatusLabel => PrintTrackingText.JobStatusLabel(Job, _tracking);
    public string CreatedLabel { get; }
    public string PageLabel => _tracking is null || Job.Status != JobStatuses.Completed ? _pageLabel : "";
    public string ErrorLabel { get; }
    public bool CanCancel { get; }
    public bool CanDelete { get; }
    public bool CanResume { get; }
    public bool CanTrack { get; }
    public bool IsUnknown { get; }
    public bool TrackingOpen => _trackingOpen;
    public bool TrackingFault => _trackingFailed || PrintTrackingText.IsFault(_tracking);
    public string TrackingSummary => _tracking is not null ? PrintTrackingText.Summary(_tracking)
        : _trackingFailed ? "暂时无法读取作业状态" : "正在读取作业状态…";
    public string TrackingDetails => string.Join(Environment.NewLine, PrintTrackingText.Details(_tracking));

    internal void SetTracking(PrintTrackingDto? tracking, bool open, bool failed)
    {
        failed = open && failed;
        if (ReferenceEquals(_tracking, tracking) && _trackingOpen == open && _trackingFailed == failed)
            return;
        _tracking = tracking;
        _trackingOpen = open;
        _trackingFailed = failed;
        OnPropertyChanged(nameof(TrackingOpen));
        OnPropertyChanged(nameof(TrackingFault));
        OnPropertyChanged(nameof(TrackingSummary));
        OnPropertyChanged(nameof(TrackingDetails));
        OnPropertyChanged(nameof(StatusLabel));
        OnPropertyChanged(nameof(PageLabel));
        OnPropertyChanged(nameof(Summary));
    }

    public string Summary => $"{KindLabel} {StatusLabel} · {CreatedLabel}";
}
