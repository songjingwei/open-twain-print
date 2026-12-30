using System.Diagnostics;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json.Serialization;

namespace OpenTwainPrint.Core;

public sealed record AppUpdateCheck(
    string CurrentVersion,
    string? LatestVersion,
    bool UpdateAvailable,
    bool BusyBlocked,
    string Platform,
    string Flavor,
    string? AssetName,
    string? AssetUrl,
    string? Sha256,
    string? ReleaseUrl,
    string? Notes,
    bool Prerelease,
    string Status);

public sealed record AppUpdateApply(
    bool Started,
    string Status,
    string? Path = null);

public interface IReleaseFeed
{
    Task<GitHubRelease?> GetLatestAsync(bool includePrerelease, CancellationToken cancellationToken);
    Task<string> DownloadTextAsync(string url, CancellationToken cancellationToken);
    Task DownloadFileAsync(string url, string destination, CancellationToken cancellationToken);
}

public sealed record GitHubRelease(
    string TagName,
    string HtmlUrl,
    string? Body,
    bool Prerelease,
    IReadOnlyList<GitHubReleaseAsset> Assets);

public sealed record GitHubReleaseAsset(string Name, string BrowserDownloadUrl);

public sealed class AppUpdateService
{
    public const string DefaultOwner = "songjingwei";
    public const string DefaultRepo = "open-twain-print";

    private readonly JobService _jobs;
    private readonly IReleaseFeed _feed;
    private readonly string _currentVersion;
    private readonly string _platform;
    private readonly string _flavor;
    private readonly string _dataDirectory;
    private readonly bool _includePrerelease;
    private readonly bool _managedMac;
    private string UpdateAsset => _managedMac ? "OpenTwainPrint-osx-arm64.dmg" : AppVersion.AssetName(_platform, _flavor, installer: true);
    private readonly object _gate = new();
    private AppUpdateCheck? _last;
    private int _busy;

    public AppUpdateService(
        JobService jobs,
        IReleaseFeed feed,
        string currentVersion,
        string platform,
        string flavor,
        string dataDirectory,
        bool includePrerelease = false,
        bool managedMac = false)
    {
        _jobs = jobs;
        _feed = feed;
        _currentVersion = AppVersion.Normalize(currentVersion);
        _platform = platform;
        _flavor = string.Equals(flavor, AppVersion.HeadlessFlavor, StringComparison.OrdinalIgnoreCase)
            ? AppVersion.HeadlessFlavor
            : AppVersion.FullFlavor;
        _dataDirectory = dataDirectory;
        _includePrerelease = includePrerelease;
        _managedMac = managedMac;
    }

    public AppUpdateCheck Snapshot() => _last ?? Idle("idle");

    public async Task<AppUpdateCheck> CheckAsync(CancellationToken cancellationToken)
    {
        if (HasActiveJobs())
            return Remember(Idle("busy"));

        GitHubRelease? release;
        try
        {
            release = await _feed.GetLatestAsync(_includePrerelease, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception)
        {
            return Remember(Idle("unavailable"));
        }

        if (release is null || string.IsNullOrWhiteSpace(release.TagName))
            return Remember(Idle("none"));

        var latest = AppVersion.Normalize(release.TagName);
        var assetName = UpdateAsset;
        var asset = release.Assets.FirstOrDefault(a =>
            string.Equals(a.Name, assetName, StringComparison.OrdinalIgnoreCase));
        if (asset is null)
            return Remember(new AppUpdateCheck(
                _currentVersion, latest, false, false, _platform, _flavor,
                assetName, null, null, release.HtmlUrl, release.Body, release.Prerelease, "missing-asset"));

        string? sha = null;
        var sums = release.Assets.FirstOrDefault(a =>
            string.Equals(a.Name, "SHA256SUMS.txt", StringComparison.OrdinalIgnoreCase));
        if (sums is not null)
        {
            try
            {
                var text = await _feed.DownloadTextAsync(sums.BrowserDownloadUrl, cancellationToken).ConfigureAwait(false);
                AppVersion.ParseSha256Sums(text).TryGetValue(asset.Name, out sha);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch
            {
                sha = null;
            }
        }

        var newer = AppVersion.Compare(latest, _currentVersion) > 0;
        return Remember(new AppUpdateCheck(
            _currentVersion,
            latest,
            newer,
            false,
            _platform,
            _flavor,
            asset.Name,
            asset.BrowserDownloadUrl,
            sha,
            release.HtmlUrl,
            release.Body,
            release.Prerelease,
            newer ? "available" : "current"));
    }

    public async Task<AppUpdateApply> ApplyAsync(CancellationToken cancellationToken)
    {
        if (Interlocked.CompareExchange(ref _busy, 1, 0) != 0)
            return new AppUpdateApply(false, "busy");

        try
        {
            if (HasActiveJobs())
                return new AppUpdateApply(false, "busy");

            var check = _last;
            if (check is null || !check.UpdateAvailable || string.IsNullOrWhiteSpace(check.AssetUrl) ||
                string.IsNullOrWhiteSpace(check.AssetName))
            {
                check = await CheckAsync(cancellationToken).ConfigureAwait(false);
            }

            if (HasActiveJobs())
                return new AppUpdateApply(false, "busy");
            if (!check.UpdateAvailable)
                return new AppUpdateApply(false, check.Status);
            if (string.IsNullOrWhiteSpace(check.AssetUrl) || string.IsNullOrWhiteSpace(check.AssetName))
                return new AppUpdateApply(false, "missing-asset");
            if (!AppVersion.LooksLikeSha256(check.Sha256))
                return new AppUpdateApply(false, "missing-hash");
            if (!OperatingSystem.IsWindows() && !OperatingSystem.IsMacOS())
                return new AppUpdateApply(false, "unsupported-platform");

            var dir = Path.Combine(_dataDirectory, "updates");
            Directory.CreateDirectory(dir);
            var destination = Path.Combine(dir, check.AssetName);
            if (File.Exists(destination))
                File.Delete(destination);

            await _feed.DownloadFileAsync(check.AssetUrl, destination, cancellationToken).ConfigureAwait(false);
            var actual = await HashFileAsync(destination, cancellationToken).ConfigureAwait(false);
            if (!string.Equals(actual, check.Sha256, StringComparison.OrdinalIgnoreCase))
            {
                File.Delete(destination);
                return new AppUpdateApply(false, "hash-mismatch");
            }

            if (HasActiveJobs())
            {
                File.Delete(destination);
                return new AppUpdateApply(false, "busy");
            }

            if (_managedMac && OperatingSystem.IsMacOS())
            {
                var executable = await MacAgentUpdate.StageAsync(destination, check.LatestVersion!, cancellationToken);
                if (HasActiveJobs()) return new AppUpdateApply(false, "busy");
                return new AppUpdateApply(true, "restart-agent", executable);
            }
            StartInstaller(destination);
            return new AppUpdateApply(true, "started", destination);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            return new AppUpdateApply(false, "failed");
        }
        finally
        {
            Interlocked.Exchange(ref _busy, 0);
        }
    }

    private bool HasActiveJobs()
    {
        static bool Active(Job job) => job.Status is "accepted" or "running" or "paused";
        return _jobs.List("scan").Any(Active) || _jobs.List("print").Any(Active);
    }

    private AppUpdateCheck Idle(string status) => new(
        _currentVersion, null, false, status == "busy", _platform, _flavor,
        UpdateAsset,
        null, null, null, null, false, status);

    private AppUpdateCheck Remember(AppUpdateCheck value)
    {
        lock (_gate) _last = value;
        return value;
    }

    internal static async Task<string> HashFileAsync(string path, CancellationToken cancellationToken)
    {
        await using var stream = File.OpenRead(path);
        var hash = await SHA256.HashDataAsync(stream, cancellationToken).ConfigureAwait(false);
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    internal static ProcessStartInfo CreateInstallStartInfo(string path)
    {
        if (OperatingSystem.IsWindows())
        {
            return new ProcessStartInfo(path)
            {
                UseShellExecute = true,
                Arguments = "/VERYSILENT /NORESTART /OTPAGENTUPDATE=1",
                WorkingDirectory = Path.GetDirectoryName(path) ?? Environment.CurrentDirectory,
            };
        }

        if (OperatingSystem.IsMacOS())
        {
            return new ProcessStartInfo("/usr/bin/open")
            {
                UseShellExecute = false,
                ArgumentList = { "-W", "-n", "-a", "Terminal", path },
            };
        }

        throw new PlatformNotSupportedException();
    }

    private static void StartInstaller(string path)
    {
        if (OperatingSystem.IsMacOS())
        {
            var script = Path.Combine(Path.GetTempPath(), "otp-apply-update.sh");
            var payload = Path.Combine(Path.GetTempPath(), "otp-update-payload").Replace("\\", "/", StringComparison.Ordinal);
            var zip = path.Replace("\\", "/", StringComparison.Ordinal);
            File.WriteAllText(script, $"""
#!/bin/bash
set -euo pipefail
PAYLOAD="{payload}"
ZIP="{zip}"
rm -rf "$PAYLOAD"
mkdir -p "$PAYLOAD"
unzip -qo "$ZIP" -d "$PAYLOAD"
ROOT="$(find "$PAYLOAD" -name OpenTwainPrint.Agent -type f | head -n 1)"
if [[ -z "$ROOT" ]]; then
  echo "Update archive is missing OpenTwainPrint.Agent" >&2
  exit 1
fi
DIR="$(cd "$(dirname "$ROOT")" && pwd)"
HEADLESS_FLAG=""
if [[ ! -x "$DIR/desktop/OpenTwainPrint.Desktop" && ! -d "$DIR/desktop/OpenTwainPrint.Desktop.app" ]]; then
  HEADLESS_FLAG="--headless"
fi
OTP_AGENT_UPDATE=1 bash "$DIR/install-autostart-mac.sh" --source-dir "$DIR" $HEADLESS_FLAG
""");
            File.SetUnixFileMode(script, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            Process.Start(new ProcessStartInfo("/usr/bin/open")
            {
                UseShellExecute = false,
                ArgumentList = { "-n", "-a", "Terminal", script },
            });
            return;
        }

        Process.Start(CreateInstallStartInfo(path));
    }
}

public sealed class GitHubReleaseFeed : IReleaseFeed
{
    private readonly HttpClient _http;
    private readonly string _latestUrl;
    private readonly string _releasesUrl;

    public GitHubReleaseFeed(HttpClient http, string owner = AppUpdateService.DefaultOwner, string repo = AppUpdateService.DefaultRepo)
    {
        _http = http;
        _latestUrl = $"https://api.github.com/repos/{owner}/{repo}/releases/latest";
        _releasesUrl = $"https://api.github.com/repos/{owner}/{repo}/releases?per_page=100";
    }

    public async Task<GitHubRelease?> GetLatestAsync(bool includePrerelease, CancellationToken cancellationToken)
    {
        if (includePrerelease)
        {
            using var list = await SendAsync(_releasesUrl, cancellationToken).ConfigureAwait(false);
            if (!list.IsSuccessStatusCode)
                return null;
            var releases = await list.Content.ReadFromJsonAsync(AppUpdateJson.Default.GitHubReleaseWireArray, cancellationToken)
                .ConfigureAwait(false);
            return releases?
                .Select(ToModel)
                .FirstOrDefault(r => IsAgentTag(r.TagName) && r.Assets.Count > 0);
        }

        using var response = await SendAsync(_latestUrl, cancellationToken).ConfigureAwait(false);
        if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
            return null;
        response.EnsureSuccessStatusCode();
        var wire = await response.Content.ReadFromJsonAsync(AppUpdateJson.Default.GitHubReleaseWire, cancellationToken)
            .ConfigureAwait(false);
        return wire is null || !IsAgentTag(wire.TagName) ? null : ToModel(wire);
    }

    internal static bool IsAgentTag(string? tag)
    {
        return tag is ['v', >= '0' and <= '9', ..];
    }

    public async Task<string> DownloadTextAsync(string url, CancellationToken cancellationToken)
    {
        using var response = await SendAsync(url, cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task DownloadFileAsync(string url, string destination, CancellationToken cancellationToken)
    {
        using var response = await SendAsync(url, cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        await using var input = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        await using var output = File.Create(destination);
        await input.CopyToAsync(output, cancellationToken).ConfigureAwait(false);
    }

    private async Task<HttpResponseMessage> SendAsync(string url, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.TryAddWithoutValidation("User-Agent", "OpenTwainPrint");
        request.Headers.TryAddWithoutValidation("Accept", "application/vnd.github+json");
        return await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
    }

    private static GitHubRelease ToModel(GitHubReleaseWire wire) => new(
        wire.TagName ?? "",
        wire.HtmlUrl ?? "",
        wire.Body,
        wire.Prerelease,
        (wire.Assets ?? []).Select(a => new GitHubReleaseAsset(a.Name ?? "", a.BrowserDownloadUrl ?? "")).ToArray());
}

internal sealed class GitHubReleaseWire
{
    [JsonPropertyName("tag_name")] public string? TagName { get; init; }
    [JsonPropertyName("html_url")] public string? HtmlUrl { get; init; }
    [JsonPropertyName("body")] public string? Body { get; init; }
    [JsonPropertyName("prerelease")] public bool Prerelease { get; init; }
    [JsonPropertyName("assets")] public GitHubReleaseAssetWire[]? Assets { get; init; }
}

internal sealed class GitHubReleaseAssetWire
{
    [JsonPropertyName("name")] public string? Name { get; init; }
    [JsonPropertyName("browser_download_url")] public string? BrowserDownloadUrl { get; init; }
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(GitHubReleaseWire))]
[JsonSerializable(typeof(GitHubReleaseWire[]))]
internal partial class AppUpdateJson : JsonSerializerContext;
