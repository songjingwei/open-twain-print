using System.Net;
using OpenTwainPrint.Client;
using Xunit;

namespace OpenTwainPrint.Client.Tests;

public sealed class NoRedirectHandlerTests
{
    [Fact]
    public async Task DefaultHandler_DoesNotFollowRedirectOffLoopback()
    {
        var port = GetFreePort();
        using var listener = new HttpListener();
        listener.Prefixes.Add($"http://127.0.0.1:{port}/");
        listener.Start();
        var serve = Task.Run(async () =>
        {
            var ctx = await listener.GetContextAsync();
            ctx.Response.StatusCode = 302;
            ctx.Response.RedirectLocation = "https://example.com/loot";
            ctx.Response.Close();
        });

        try
        {
            await using var client = AgentClient.Create($"http://127.0.0.1:{port}");
            var ex = await Assert.ThrowsAsync<OtpException>(() => client.HealthAsync());
            Assert.Equal(302, ex.Status);
        }
        finally
        {
            listener.Stop();
            try { await serve.WaitAsync(TimeSpan.FromSeconds(2)); } catch { }
        }
    }

    private static int GetFreePort()
    {
        var tcp = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
        tcp.Start();
        var p = ((IPEndPoint)tcp.LocalEndpoint).Port;
        tcp.Stop();
        return p;
    }
}
