using OpenTwainPrint.Client;

namespace OpenTwainPrint.Desktop.Services;

public static class PrintTrackingText
{
    public const int SoftLimit = 4;

    public static bool IsDeviceTerminal(string? state) =>
        state is PrintTrackingStates.Completed or PrintTrackingStates.Cancelled or PrintTrackingStates.Aborted;

    public static bool ShouldStopPolling(PrintTrackingDto? tracking, JobDto? job, bool unsupported, int softFailures, bool collapsed = false)
    {
        if (collapsed || unsupported)
            return true;
        var active = job is null || UiText.IsActive(job.Status);
        if (softFailures >= SoftLimit && !active)
            return true;
        if (tracking is null)
            return false;
        if (IsDeviceTerminal(tracking.State))
            return true;
        if (tracking.State == PrintTrackingStates.Unavailable)
            return !active;
        return false;
    }

    public static bool IsFault(PrintTrackingDto? tracking)
    {
        if (tracking is null)
            return false;
        if (tracking.State is PrintTrackingStates.Stopped or PrintTrackingStates.Aborted or PrintTrackingStates.Unknown)
            return true;
        return tracking.Reasons.Any(reason =>
        {
            var lower = reason.ToLowerInvariant();
            return lower.Contains("jam", StringComparison.Ordinal) ||
                lower.Contains("media-empty", StringComparison.Ordinal) ||
                lower.Contains("offline", StringComparison.Ordinal) ||
                lower.Contains("error", StringComparison.Ordinal);
        });
    }

    public static string JobStatusLabel(JobDto job, PrintTrackingDto? tracking)
    {
        if (tracking is not null && job.Kind == JobKinds.Print && job.Status == JobStatuses.Completed)
            return "已提交";
        return UiText.JobStatus(job.Status);
    }

    public static string SourceLabel(string? source)
    {
        if (string.IsNullOrWhiteSpace(source))
            return "未知来源";
        return string.Join(" 与 ", source.Split('+', StringSplitOptions.TrimEntries).Select(part => part.ToLowerInvariant() switch
        {
            PrintTrackingSources.Windows => "Windows 打印队列",
            PrintTrackingSources.Ipp => "IPP 设备",
            PrintTrackingSources.Cups => "CUPS 打印队列",
            PrintTrackingSources.Mock => "模拟",
            PrintTrackingSources.None => "无设备作业",
            _ => part,
        }));
    }

    public static string StateLabel(string? state, string? source = null) => state switch
    {
        PrintTrackingStates.Pending => "等待处理",
        PrintTrackingStates.Processing => "作业处理中",
        PrintTrackingStates.Stopped => "已停止",
        PrintTrackingStates.Completed => CompletedLabel(source),
        PrintTrackingStates.Cancelled => "已取消",
        PrintTrackingStates.Aborted => "已中止",
        PrintTrackingStates.Unknown => "未知",
        PrintTrackingStates.Unavailable => "无法查询设备作业",
        _ => string.IsNullOrWhiteSpace(state) ? "未知" : state,
    };

    public static string Summary(PrintTrackingDto? tracking)
    {
        if (tracking is null)
            return "";
        var live = tracking.Live ? "实时" : "非实时";
        return $"{StateLabel(tracking.State, tracking.Source)} · {live} · {SourceLabel(tracking.Source)}";
    }

    public static IReadOnlyList<string> Details(PrintTrackingDto? tracking)
    {
        if (tracking is null)
            return [];
        var lines = new List<string>();
        if (!string.IsNullOrWhiteSpace(tracking.ExternalJobId))
            lines.Add($"设备作业标识：{tracking.ExternalJobId}");
        if (tracking.Reasons.Length > 0)
            lines.Add("原因：" + string.Join("、", tracking.Reasons.Select(DeviceStatusText.ReasonLabel)));
        var impressions = CountLine("面", tracking.ImpressionsCompleted, tracking.ImpressionsTotal);
        var sheets = CountLine("张", tracking.SheetsCompleted, tracking.SheetsTotal);
        if (impressions is not null)
            lines.Add(impressions);
        if (sheets is not null)
            lines.Add(sheets);
        if (impressions is null && sheets is null)
            lines.Add("处理计数未知（已提交或队列消失不等于出纸）");
        if (IsFault(tracking) || tracking.State is PrintTrackingStates.Processing or PrintTrackingStates.Completed)
            lines.Add("请核对纸张，勿自动重印");
        return lines;
    }

    public static PrintTrackingDto Unavailable(string jobId) => new()
    {
        JobId = jobId,
        Source = PrintTrackingSources.None,
        ExternalJobId = null,
        State = PrintTrackingStates.Unavailable,
        Reasons = [],
        ImpressionsCompleted = null,
        ImpressionsTotal = null,
        SheetsCompleted = null,
        SheetsTotal = null,
        ObservedAt = DateTimeOffset.UtcNow,
        Live = false,
    };

    public static PrintTrackingDto MarkStale(PrintTrackingDto tracking)
    {
        if (!tracking.Live)
            return tracking;
        return new()
        {
            JobId = tracking.JobId,
            Source = tracking.Source,
            ExternalJobId = tracking.ExternalJobId,
            State = tracking.State,
            Reasons = tracking.Reasons,
            ImpressionsCompleted = tracking.ImpressionsCompleted,
            ImpressionsTotal = tracking.ImpressionsTotal,
            SheetsCompleted = tracking.SheetsCompleted,
            SheetsTotal = tracking.SheetsTotal,
            ObservedAt = tracking.ObservedAt,
            Live = false,
        };
    }

    public static bool IsNewer(PrintTrackingDto next, PrintTrackingDto? prev)
    {
        if (prev is null)
            return true;
        if (!string.Equals(next.JobId, prev.JobId, StringComparison.Ordinal))
            return true;
        return next.ObservedAt >= prev.ObservedAt;
    }

    private static string CompletedLabel(string? source)
    {
        var key = source?.Split('+', 2)[0].Trim().ToLowerInvariant();
        return key switch
        {
            PrintTrackingSources.Windows or PrintTrackingSources.Cups => "队列报告完成",
            PrintTrackingSources.Ipp or PrintTrackingSources.Mock => "设备报告完成",
            _ => "报告完成",
        };
    }

    private static string? CountLine(string kind, int? completed, int? total)
    {
        if (completed is null && total is null)
            return null;
        if (completed is null)
            return $"{kind}已处理数未知";
        if (total is null or <= 0)
            return $"已处理 {completed} {kind}（总数未知）";
        return $"已处理 {completed}/{total} {kind}";
    }
}
