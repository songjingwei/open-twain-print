using OpenTwainPrint.Desktop.ViewModels;

namespace OpenTwainPrint.Desktop.Services;

public static class JobProgress
{
    public static string Banner(IReadOnlyList<JobRow> rows, string? previewJobId)
    {
        var focus = rows.FirstOrDefault(r => previewJobId is not null && r.JobId == previewJobId)
            ?? rows.FirstOrDefault(r => r.CanCancel)
            ?? rows.FirstOrDefault();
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
