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
        var extra = DeviceStatusText.JobProgressLine(row.Job);
        var error = DeviceStatusText.JobErrorLabel(row.Job);
        var parts = new List<string> { $"{row.KindLabel}{row.StatusLabel}" };
        if (!string.IsNullOrEmpty(extra)) parts.Add(extra);
        if (!string.IsNullOrEmpty(error)) parts.Add(error);
        return string.Join(" · ", parts);
    }
}
