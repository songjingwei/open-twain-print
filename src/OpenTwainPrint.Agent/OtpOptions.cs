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

    /// <summary>
    /// Mock scanners/printers for local integration. Off in published Production builds
    /// (installer / zip). On for <c>dotnet run</c> (Development) or <c>OTP_MOCK=1</c>.
    /// </summary>
    public bool IncludeMockDevices => EnvFlag("OTP_MOCK") ?? IsDevelopmentHost();

    /// <summary>Include GitHub prereleases when checking for updates (<c>OTP_UPDATE_PRERELEASE=1</c>).</summary>
    public bool IncludePrereleaseUpdates => EnvFlag("OTP_UPDATE_PRERELEASE") == true;

    public static bool? EnvFlag(string name)
    {
        var raw = Environment.GetEnvironmentVariable(name);
        if (string.IsNullOrWhiteSpace(raw))
            return null;
        if (raw is "0" || raw.Equals("false", StringComparison.OrdinalIgnoreCase)
            || raw.Equals("no", StringComparison.OrdinalIgnoreCase))
            return false;
        return true;
    }

    public static bool IsDevelopmentHost()
    {
        var env = Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT")
            ?? Environment.GetEnvironmentVariable("DOTNET_ENVIRONMENT");
        return string.Equals(env, "Development", StringComparison.OrdinalIgnoreCase);
    }
}
