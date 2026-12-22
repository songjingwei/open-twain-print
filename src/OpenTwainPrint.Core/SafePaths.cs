namespace OpenTwainPrint.Core;

internal static class SafePaths
{
    public static void EnsureSafeId(string id, string label)
    {
        if (string.IsNullOrWhiteSpace(id))
        {
            throw new JobException(400, "validation.invalidRequest", $"{label} must not be empty.");
        }

        if (id.Contains('/') || id.Contains('\\') || id.Contains("..") || id.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
        {
            throw new JobException(400, "validation.invalidRequest", $"{label} contains invalid path characters.");
        }
    }

    public static string JobDirectory(string dataDirectory, string jobId)
    {
        EnsureSafeId(jobId, "jobId");
        return Path.Combine(dataDirectory, "jobs", jobId);
    }

    public static string PageFilePath(string dataDirectory, string jobId, string pageId)
    {
        EnsureSafeId(pageId, "pageId");
        return Path.Combine(JobDirectory(dataDirectory, jobId), "pages", pageId + ".jpeg");
    }

    public static string PrintPdfPath(string dataDirectory, string jobId) =>
        Path.Combine(JobDirectory(dataDirectory, jobId), "input.pdf");

    public static string DatabasePath(string dataDirectory) =>
        Path.Combine(dataDirectory, "otp.db");
}
