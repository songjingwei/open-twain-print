using OpenTwainPrint.Agent;
using Xunit;

namespace OpenTwainPrint.Core.Tests;

public sealed class DesktopShellTests
{
    [Fact]
    public void LinuxWithoutDisplay_SkipsShell()
    {
        var previousHeadless = Environment.GetEnvironmentVariable("OTP_HEADLESS");
        var previousDisplay = Environment.GetEnvironmentVariable("DISPLAY");
        try
        {
            Environment.SetEnvironmentVariable("OTP_HEADLESS", null);
            Environment.SetEnvironmentVariable("DISPLAY", null);
            if (OperatingSystem.IsLinux())
                Assert.False(DesktopShell.ShouldStart());
        }
        finally
        {
            Environment.SetEnvironmentVariable("OTP_HEADLESS", previousHeadless);
            Environment.SetEnvironmentVariable("DISPLAY", previousDisplay);
        }
    }

    [Theory]
    [InlineData("1", true)]
    [InlineData("true", true)]
    [InlineData("TRUE", true)]
    [InlineData("yes", true)]
    [InlineData("0", false)]
    [InlineData("false", false)]
    [InlineData("no", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void IsHeadless_ParsesEnvValues(string? value, bool expected)
    {
        var previous = Environment.GetEnvironmentVariable("OTP_HEADLESS");
        try
        {
            Environment.SetEnvironmentVariable("OTP_HEADLESS", value);
            Assert.Equal(expected, DesktopShell.IsHeadless());
        }
        finally
        {
            Environment.SetEnvironmentVariable("OTP_HEADLESS", previous);
        }
    }

    [Fact]
    public void HeadlessEnv_SkipsShell()
    {
        var previous = Environment.GetEnvironmentVariable("OTP_HEADLESS");
        try
        {
            Environment.SetEnvironmentVariable("OTP_HEADLESS", "1");
            Assert.True(DesktopShell.IsHeadless());
            Assert.False(DesktopShell.ShouldStart());
        }
        finally
        {
            Environment.SetEnvironmentVariable("OTP_HEADLESS", previous);
        }
    }

    [Fact]
    public void FindDesktopExecutable_MissingSibling_ReturnsNull()
    {
        var dir = Path.Combine(Path.GetTempPath(), "otp-desktop-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            Assert.Null(DesktopShell.FindDesktopExecutable(dir));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void FindDesktopExecutable_FindsPublishedFile()
    {
        var dir = Path.Combine(Path.GetTempPath(), "otp-desktop-" + Guid.NewGuid().ToString("N"));
        var desktop = Path.Combine(dir, DesktopShell.DesktopDirectoryName);
        Directory.CreateDirectory(desktop);
        var name = OperatingSystem.IsWindows() ? DesktopShell.DesktopBaseName + ".exe" : DesktopShell.DesktopBaseName;
        var path = Path.Combine(desktop, name);
        File.WriteAllText(path, "stub");
        try
        {
            Assert.Equal(path, DesktopShell.FindDesktopExecutable(dir));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void CreateStartInfo_PassesAgentUrlAndParentPid()
    {
        var info = DesktopShell.CreateStartInfo("/tmp/OpenTwainPrint.Desktop", "http://127.0.0.1:54321", 4242);
        Assert.Equal(["--agent-url", "http://127.0.0.1:54321", "--parent-pid", "4242"], info.ArgumentList);
    }

    [Fact]
    public void PickLoopbackUrl_UsesBoundAddress_NotHardcodedPort()
    {
        Assert.Equal(
            "http://127.0.0.1:54321/",
            DesktopShell.PickLoopbackUrl(["http://127.0.0.1:54321"]));
        Assert.Equal(
            "http://127.0.0.1:1234/",
            DesktopShell.PickLoopbackUrl(["http://localhost:9999", "http://127.0.0.1:1234"]));
        Assert.Null(DesktopShell.PickLoopbackUrl(["http://0.0.0.0:19876", "https://example.com"]));
        Assert.Null(DesktopShell.PickLoopbackUrl(["http://127.0.0.1:0"]));
    }
}
