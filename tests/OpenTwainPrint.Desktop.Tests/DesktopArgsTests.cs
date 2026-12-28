using OpenTwainPrint.Desktop;
using Xunit;

namespace OpenTwainPrint.Desktop.Tests;

public sealed class DesktopArgsTests
{
    [Fact]
    public void Parse_DefaultsUrl_WhenOmitted()
    {
        var parsed = DesktopArgs.Parse(["--parent-pid", "42"]);
        Assert.Equal(new Uri("http://127.0.0.1:19876/"), parsed.AgentUrl);
        Assert.Equal(42, parsed.ParentPid);
    }

    [Fact]
    public void Parse_AcceptsEqualsForm_AndIpv6Loopback()
    {
        var parsed = DesktopArgs.Parse(["--agent-url=http://[::1]:54321/", "--parent-pid=9"]);
        Assert.Equal("http", parsed.AgentUrl.Scheme);
        Assert.True(parsed.AgentUrl.Host is "::1" or "[::1]");
        Assert.Equal(54321, parsed.AgentUrl.Port);
        Assert.Equal(9, parsed.ParentPid);
    }

    [Theory]
    [InlineData("http://0.0.0.0:19876/")]
    [InlineData("http://192.168.1.8:19876/")]
    [InlineData("https://example.com/")]
    [InlineData("http://127.0.0.1:19876/api")]
    [InlineData("http://127.0.0.1:19876/?x=1")]
    public void Parse_RejectsNonLoopback(string url)
    {
        var ex = Assert.Throws<ArgumentException>(() => DesktopArgs.Parse(["--agent-url", url, "--parent-pid", "1"]));
        Assert.Contains("loopback", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Parse_ParentPidOptional_DefaultsZero()
    {
        var parsed = DesktopArgs.Parse(["--agent-url", "http://localhost:19876/"]);
        Assert.Equal(0, parsed.ParentPid);
        Assert.Equal("localhost", parsed.AgentUrl.Host);
    }
}
