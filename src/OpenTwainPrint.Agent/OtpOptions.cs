namespace OpenTwainPrint.Agent;

public sealed class OtpOptions
{
    public string ListenUrl { get; init; } = "http://127.0.0.1:19876";

    public string DataDirectory
    {
        get
        {
            var fromEnv = Environment.GetEnvironmentVariable("OTP_DATA_DIR");
            if (!string.IsNullOrWhiteSpace(fromEnv))
                return Path.GetFullPath(fromEnv);
            var baseDir = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            return Path.Combine(baseDir, "OpenTwainPrint");
        }
    }

    public int RetentionDays
    {
        get
        {
            var raw = Environment.GetEnvironmentVariable("OTP_RETENTION_DAYS");
            if (string.IsNullOrWhiteSpace(raw))
                return 7;
            if (!int.TryParse(raw, out var days) || days < 0)
                return 7;
            return days;
        }
    }
}
