using OpenTwainPrint.Client;
using Xunit;

namespace OpenTwainPrint.Client.Tests;

public sealed class LoopbackTests
{
    [Fact]
    public void Create_RejectsNonLoopback()
    {
        Assert.Throws<ArgumentException>(() => AgentClient.Create("https://example.com"));
        Assert.Throws<ArgumentException>(() => AgentClient.Create("http://127.0.0.1:19876/extra"));
        Assert.Throws<ArgumentException>(() => AgentClient.Create("http://alice:secret@127.0.0.1:19876"));
        using var ok = AgentClient.Create("http://127.0.0.1:19876");
        using var local = AgentClient.Create("http://localhost:19876");
        using var ipv6 = AgentClient.Create("http://[::1]:19876");
    }

    [Fact]
    public void RequireLoopbackOrigin_AcceptsIpv6BracketHost()
    {
        var origin = Loopback.RequireLoopbackOrigin(new Uri("http://[::1]:19876/"));
        Assert.Equal("http://[::1]:19876/", origin.ToString());
        Assert.Equal("[::1]", origin.Host);
    }

    [Fact]
    public void EventsUrl_UsesWsOnLoopbackIpv6()
    {
        var origin = Loopback.RequireLoopbackOrigin(new Uri("http://[::1]:19876"));
        Assert.Equal("ws://[::1]:19876/api/v1/events", Loopback.EventsUrl(origin).ToString());
    }
}
