using OpenTwainPrint.Client;
using OpenTwainPrint.Desktop.ViewModels;

namespace OpenTwainPrint.Desktop.Services;

public static class JobProgress
{
    public static string Banner(IReadOnlyList<JobRow> rows, string? previewJobId, string? kind = null)
    {
        var pool = string.IsNullOrEmpty(kind)
            ? rows
            : rows.Where(r => string.Equals(r.Job.Kind, kind, StringComparison.Ordinal)).ToList();
        var preview = kind is null or JobKinds.Scan ? previewJobId : null;
        var focus = pool.FirstOrDefault(r => preview is not null && r.JobId == preview)
            ?? pool.FirstOrDefault(r => r.CanCancel)
            ?? pool.FirstOrDefault();
        if (focus is null)
            return "";
        return Format(focus);
    }

    public static string Format(JobRow row)
    {
        var pages = row.Job.PageCount > 0 ? $" · 已处理 {row.Job.PageCount} 页" : "";
        return $"{row.KindLabel}{row.StatusLabel}{pages}";
    }
}
