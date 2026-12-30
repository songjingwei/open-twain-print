using OpenTwainPrint.Core;
using Xunit;

namespace OpenTwainPrint.Core.Tests;

public sealed class AppUpdateTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("otp-update-").FullName;
    public void Dispose() => TestDataDirectory.Delete(_dir);

    [Fact]
    public async Task Check_ReportsAvailableReleaseAndHash()
    {
        var service = new AppUpdateService(new JobService(_dir), new StubFeed(), "0.1.0", "win-x64", "full", _dir);
        var check = await service.CheckAsync(CancellationToken.None);
        Assert.Equal("available", check.Status);
        Assert.True(check.UpdateAvailable);
        Assert.Equal("0.2.0", check.LatestVersion);
        Assert.Equal("OpenTwainPrint-win-x64-setup.exe", check.AssetName);
        Assert.Equal(StubFeed.Hash, check.Sha256);
        Assert.False(check.BusyBlocked);
    }

    [Fact]
    public async Task Check_CurrentWhenAlreadyOnLatest()
    {
        var service = new AppUpdateService(new JobService(_dir), new StubFeed(), "0.2.0", "win-x64", "full", _dir);
        var check = await service.CheckAsync(CancellationToken.None);
        Assert.Equal("current", check.Status);
        Assert.False(check.UpdateAvailable);
    }

    [Fact]
    public async Task Apply_RejectsMissingHash()
    {
        var service = new AppUpdateService(new JobService(_dir), new StubFeed { IncludeHash = false }, "0.1.0", "win-x64", "full", _dir);
        var result = await service.ApplyAsync(CancellationToken.None);
        Assert.False(result.Started);
        Assert.Equal("missing-hash", result.Status);
    }

    [Fact]
    public async Task Apply_DeletesFileWhenHashMismatches()
    {
        var feed = new StubFeed { Payload = [1, 2, 3], HashOverride = new string('a', 64) };
        var service = new AppUpdateService(new JobService(_dir), feed, "0.1.0", "win-x64", "full", _dir);
        var result = await service.ApplyAsync(CancellationToken.None);
        Assert.False(result.Started);
        // Linux has no in-app Agent installer and rejects apply before downloading.
        Assert.Equal(OperatingSystem.IsLinux() ? "unsupported-platform" : "hash-mismatch", result.Status);
        var updates = Path.Combine(_dir, "updates");
        Assert.True(!Directory.Exists(updates) || !Directory.EnumerateFiles(updates).Any());
    }

    [Theory]
    [InlineData("v1.2.3", true)]
    [InlineData("v1.2.3-beta.1", true)]
    [InlineData("desktop-v9.0.0", false)]
    [InlineData("v", false)]
    [InlineData(null, false)]
    public void AgentFeedIgnoresDesktopTags(string? tag, bool expected) =>
        Assert.Equal(expected, GitHubReleaseFeed.IsAgentTag(tag));

    [Fact]
    public void WindowsInstallArgs_AreSilentPerUser()
    {
        if (!OperatingSystem.IsWindows())
            return;
        var info = AppUpdateService.CreateInstallStartInfo(@"C:\tmp\OpenTwainPrint-win-x64-setup.exe");
        Assert.Equal("/VERYSILENT /NORESTART /OTPAGENTUPDATE=1", info.Arguments);
        Assert.True(info.UseShellExecute);
    }

    private sealed class StubFeed : IReleaseFeed
    {
        public const string Hash = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
        public bool IncludeHash { get; init; } = true;
        public byte[] Payload { get; init; } = [9, 8, 7];
        public string? HashOverride { get; init; }

        public Task<GitHubRelease?> GetLatestAsync(bool includePrerelease, CancellationToken cancellationToken) =>
            Task.FromResult<GitHubRelease?>(new GitHubRelease(
                "v0.2.0",
                "https://github.com/songjingwei/open-twain-print/releases/tag/v0.2.0",
                "notes",
                false,
                [
                    new GitHubReleaseAsset("OpenTwainPrint-win-x64-setup.exe", "https://example.test/setup.exe"),
                    new GitHubReleaseAsset("SHA256SUMS.txt", "https://example.test/SHA256SUMS.txt"),
                ]));

        public Task<string> DownloadTextAsync(string url, CancellationToken cancellationToken)
        {
            var hash = IncludeHash ? (HashOverride ?? Hash) : new string('b', 63);
            return Task.FromResult(IncludeHash
                ? $"{hash}  OpenTwainPrint-win-x64-setup.exe\n"
                : "not a sums file\n");
        }

        public Task DownloadFileAsync(string url, string destination, CancellationToken cancellationToken) =>
            File.WriteAllBytesAsync(destination, Payload, cancellationToken);
    }
}
