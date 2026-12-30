using System.Diagnostics;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;

namespace OpenTwainPrint.Agent;

/// <summary>
/// Optional companion MyGo process. Same lifetime rules as before: closing the window
/// must not stop the Agent. Headless / missing desktop files → HTTP/WS only.
/// </summary>
public static class DesktopShell
{
    public const string DesktopDirectoryName = "desktop";
    public const string DesktopBaseName = "OpenTwainPrint.Desktop";

    public static bool IsHeadless()
    {
        var raw = Environment.GetEnvironmentVariable("OTP_HEADLESS");
        if (string.IsNullOrWhiteSpace(raw))
            return false;
        return raw is not "0"
            && !raw.Equals("false", StringComparison.OrdinalIgnoreCase)
            && !raw.Equals("no", StringComparison.OrdinalIgnoreCase);
    }

    public static bool ShouldStart()
    {
        if (IsHeadless())
            return false;
        if (!Environment.UserInteractive)
            return false;
        // Linux without DISPLAY cannot show a window; stay HTTP/WS only.
        if (OperatingSystem.IsLinux() && string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("DISPLAY")))
            return false;
        return true;
    }

    public static void TryStart(WebApplication app)
    {
        try
        {
            TryStartCore(app);
        }
        catch (Exception ex)
        {
            app.Logger.LogError(ex, "Desktop shell failed to start; Agent continues without a window");
        }
    }

    private static void TryStartCore(WebApplication app)
    {
        if (IsHeadless())
            return;

        if (!ShouldStart())
        {
            app.Logger.LogInformation("Desktop GUI skipped (non-interactive or headless); Agent still serves HTTP/WS.");
            return;
        }

        var url = ResolveBoundUrl(app);
        if (string.IsNullOrEmpty(url))
        {
            app.Logger.LogWarning(
                "Desktop shell skipped: no loopback URL from IServerAddressesFeature after listen.");
            return;
        }

        var exe = FindDesktopExecutable();
        if (exe is null)
        {
            app.Logger.LogInformation(
                "Desktop files not found under {Dir}; Agent continues as HTTP/WS only.",
                Path.Combine(AppContext.BaseDirectory, DesktopDirectoryName));
            return;
        }

        app.Logger.LogInformation("Starting desktop process {Exe} for {Url}", exe, url);
        StartDesktopProcess(exe, url.TrimEnd('/'));
    }

    public static string? FindDesktopExecutable(string? baseDirectory = null)
    {
        var root = baseDirectory ?? AppContext.BaseDirectory;
        var desktop = Path.Combine(root, DesktopDirectoryName);
        var packaged = OperatingSystem.IsMacOS()
            ? Path.Combine(desktop, DesktopBaseName + ".app", "Contents", "MacOS", DesktopBaseName)
            : Path.Combine(desktop, OperatingSystem.IsWindows() ? DesktopBaseName + ".exe" : "opentwainprint-desktop");
        if (File.Exists(packaged)) return packaged;
        // Earlier macOS and Linux zip layouts shipped the bare executable.
        var path = OperatingSystem.IsWindows() ? packaged : Path.Combine(desktop, DesktopBaseName);
        return File.Exists(path) ? path : null;
    }

    public static ProcessStartInfo CreateStartInfo(string executable, string agentUrl, int parentPid)
    {
        var info = new ProcessStartInfo(executable)
        {
            UseShellExecute = false,
            WorkingDirectory = Path.GetDirectoryName(executable) ?? AppContext.BaseDirectory,
        };
        info.ArgumentList.Add("--agent-url");
        info.ArgumentList.Add(agentUrl);
        info.ArgumentList.Add("--parent-pid");
        info.ArgumentList.Add(parentPid.ToString());
        return info;
    }

    private static void StartDesktopProcess(string executable, string agentUrl)
    {
        Process.Start(CreateStartInfo(executable, agentUrl, Environment.ProcessId));
    }

    public static string? ResolveBoundUrl(WebApplication app)
    {
        var addresses = new List<string>();
        var feature = app.Services.GetService<IServer>()?.Features.Get<IServerAddressesFeature>();
        if (feature?.Addresses is { Count: > 0 } bound)
            addresses.AddRange(bound);
        if (addresses.Count == 0)
            addresses.AddRange(app.Urls);
        return PickLoopbackUrl(addresses);
    }

    /// <summary>
    /// Prefer the actual bound loopback address. Never invent :19876.
    /// </summary>
    public static string? PickLoopbackUrl(IEnumerable<string> addresses)
    {
        string? ipv4 = null;
        string? localhost = null;
        string? ipv6 = null;
        foreach (var raw in addresses)
        {
            if (!Uri.TryCreate(raw.Trim().TrimEnd('/'), UriKind.Absolute, out var uri))
                continue;
            if (uri.Scheme is not ("http" or "https") || uri.Port is 0 or -1)
                continue;

            var normalized = uri.GetLeftPart(UriPartial.Authority) + "/";
            var host = uri.Host;
            if (host == "127.0.0.1")
                ipv4 ??= normalized;
            else if (host.Equals("localhost", StringComparison.OrdinalIgnoreCase))
                localhost ??= normalized;
            else if (host is "::1" or "[::1]")
                ipv6 ??= normalized;
        }

        return ipv4 ?? localhost ?? ipv6;
    }
}
