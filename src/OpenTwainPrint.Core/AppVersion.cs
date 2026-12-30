using System.Globalization;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace OpenTwainPrint.Core;

public static class AppVersion
{
    public const string FullFlavor = "full";
    public const string HeadlessFlavor = "headless";

    public static string FromAssembly(Assembly assembly)
    {
        var informational = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        if (!string.IsNullOrWhiteSpace(informational))
        {
            var plus = informational.IndexOf('+');
            return plus >= 0 ? informational[..plus] : informational;
        }

        var version = assembly.GetName().Version;
        return version is null ? "0.0.0" : version.ToString(version.Revision > 0 ? 4 : 3);
    }

    public static string Normalize(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return "0.0.0";
        var value = raw.Trim();
        if (value.StartsWith('v') || value.StartsWith('V'))
            value = value[1..];
        var plus = value.IndexOf('+');
        return plus >= 0 ? value[..plus] : value;
    }

    public static bool IsPrerelease(string version)
    {
        var normalized = Normalize(version);
        var dash = normalized.IndexOf('-');
        return dash >= 0 && dash < normalized.Length - 1;
    }

    public static int Compare(string left, string right)
    {
        var a = Parse(left);
        var b = Parse(right);
        var core = a.Core.CompareTo(b.Core);
        if (core != 0)
            return core;
        if (a.Pre is null && b.Pre is null)
            return 0;
        if (a.Pre is null)
            return 1;
        if (b.Pre is null)
            return -1;
        return string.Compare(a.Pre, b.Pre, StringComparison.OrdinalIgnoreCase);
    }

    public static string CurrentPlatform()
    {
        if (OperatingSystem.IsWindows())
            return "win-x64";
        if (OperatingSystem.IsMacOS())
            return RuntimeInformation.ProcessArchitecture == Architecture.Arm64
                ? "osx-arm64"
                : throw new PlatformNotSupportedException("OpenTwainPrint requires Apple Silicon (arm64) on macOS.");
        if (OperatingSystem.IsLinux())
            return RuntimeInformation.ProcessArchitecture == Architecture.Arm64 ? "linux-arm64" : "linux-x64";
        return RuntimeInformation.RuntimeIdentifier;
    }

    public static string CurrentFlavor(bool hasDesktopFiles) =>
        hasDesktopFiles ? FullFlavor : HeadlessFlavor;

    public static string AssetName(string platform, string flavor, bool installer)
    {
        var headless = string.Equals(flavor, HeadlessFlavor, StringComparison.OrdinalIgnoreCase);
        var suffix = headless ? "-headless" : "";
        if (platform.StartsWith("win", StringComparison.OrdinalIgnoreCase))
            return installer
                ? $"OpenTwainPrint-{platform}{suffix}-setup.exe"
                : $"OpenTwainPrint-{platform}{suffix}.zip";
        return $"OpenTwainPrint-{platform}{suffix}.zip";
    }

    public static IReadOnlyDictionary<string, string> ParseSha256Sums(string text)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(text))
            return map;

        foreach (var rawLine in text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            var line = rawLine.Trim();
            if (line.Length == 0 || line.StartsWith('#'))
                continue;
            var match = Regex.Match(line, "^(?<hash>[0-9a-fA-F]{64})\\s+\\*?(?<name>\\S+)$");
            if (!match.Success)
                continue;
            map[Path.GetFileName(match.Groups["name"].Value)] = match.Groups["hash"].Value.ToLowerInvariant();
        }

        return map;
    }

    public static bool LooksLikeSha256(string? value) =>
        !string.IsNullOrWhiteSpace(value) && Regex.IsMatch(value, "^[0-9a-fA-F]{64}$");

    private static (Version Core, string? Pre) Parse(string version)
    {
        var normalized = Normalize(version);
        string core = normalized;
        string? pre = null;
        var dash = normalized.IndexOf('-');
        if (dash >= 0)
        {
            core = normalized[..dash];
            pre = normalized[(dash + 1)..];
        }

        var parts = core.Split('.', StringSplitOptions.RemoveEmptyEntries);
        var numbers = new int[4];
        for (var i = 0; i < Math.Min(4, parts.Length); i++)
        {
            if (!int.TryParse(parts[i], NumberStyles.Integer, CultureInfo.InvariantCulture, out numbers[i]))
                numbers[i] = 0;
        }

        return (new Version(numbers[0], numbers[1], numbers[2], numbers[3]), pre);
    }
}
