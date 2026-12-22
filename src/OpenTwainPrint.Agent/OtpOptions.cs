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
}
