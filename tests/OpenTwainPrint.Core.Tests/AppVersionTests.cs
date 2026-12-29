using OpenTwainPrint.Core;
using Xunit;

namespace OpenTwainPrint.Core.Tests;

public sealed class AppVersionTests
{
    [Theory]
    [InlineData("v1.2.3", "1.2.3")]
    [InlineData("1.2.3+abc", "1.2.3")]
    [InlineData(" V0.1.0-rc.1 ", "0.1.0-rc.1")]
    [InlineData("", "0.0.0")]
    public void Normalize_StripsPrefixAndMetadata(string raw, string expected)
    {
        Assert.Equal(expected, AppVersion.Normalize(raw));
    }

    [Fact]
    public void Compare_OrdersPrereleaseBeforeRelease()
    {
        Assert.True(AppVersion.Compare("0.2.0", "0.1.0") > 0);
        Assert.True(AppVersion.Compare("1.0.0", "1.0.0-rc.1") > 0);
        Assert.Equal(0, AppVersion.Compare("v1.0.0", "1.0.0+build"));
        Assert.True(AppVersion.IsPrerelease("1.0.0-rc.1"));
        Assert.False(AppVersion.IsPrerelease("1.0.0"));
    }

    [Fact]
    public void AssetName_MatchesReleaseArtifacts()
    {
        Assert.Equal("OpenTwainPrint-win-x64-setup.exe", AppVersion.AssetName("win-x64", "full", installer: true));
        Assert.Equal("OpenTwainPrint-win-x64-headless-setup.exe", AppVersion.AssetName("win-x64", "headless", installer: true));
        Assert.Equal("OpenTwainPrint-osx-arm64.zip", AppVersion.AssetName("osx-arm64", "full", installer: false));
        Assert.Equal("OpenTwainPrint-osx-arm64-headless.zip", AppVersion.AssetName("osx-arm64", "headless", installer: false));
    }

    [Fact]
    public void ParseSha256Sums_ReadsGnuCoreutilsFormat()
    {
        const string text = """
          0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef  OpenTwainPrint-win-x64-setup.exe
          fedcba9876543210fedcba9876543210fedcba9876543210fedcba9876543210 *OpenTwainPrint-win-x64.zip
          # comment
          not-a-hash  skip.me
          """;
        var map = AppVersion.ParseSha256Sums(text);
        Assert.Equal("0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef", map["OpenTwainPrint-win-x64-setup.exe"]);
        Assert.Equal("fedcba9876543210fedcba9876543210fedcba9876543210fedcba9876543210", map["OpenTwainPrint-win-x64.zip"]);
        Assert.False(map.ContainsKey("skip.me"));
        Assert.True(AppVersion.LooksLikeSha256(map["OpenTwainPrint-win-x64-setup.exe"]));
    }
}
