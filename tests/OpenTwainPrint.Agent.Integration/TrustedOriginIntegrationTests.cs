using System.Net;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using Xunit;

namespace OpenTwainPrint.Agent.Integration;

public sealed class TrustedOriginIntegrationTests
{
    private const string Trusted = "https://school.example";
    private const string ChromePreflightHeaders = "x-otp-console,content-type,idempotency-key";
    private static readonly TimeSpan Start = TimeSpan.FromSeconds(90);
    private static readonly TimeSpan WsIo = TimeSpan.FromSeconds(10);

    [Fact]
    public async Task Default_NoTrustedOrigin_RejectsCrossSiteAndBadHost()
    {
        var dir = TempDir();
        try
        {
            await using var agent = await AgentProcessHost.StartAsync(dir).WaitAsync(Start);
            using var http = Client(agent);
            foreach (var o in new[] { Trusted, "https://evil.example", "not-uri", "https://a,https://b" })
            {
                using var r = await Send(http, HttpMethod.Get, "api/v1/devices", o, "1");
                Assert.Equal(HttpStatusCode.Forbidden, r.StatusCode);
            }
            using (var pre = await Preflight(http, Trusted, "POST", "content-type"))
            {
                Assert.Equal(HttpStatusCode.Forbidden, pre.StatusCode);
                Assert.False(pre.Headers.Contains("Access-Control-Allow-Origin"));
            }
            var badHost = new HttpRequestMessage(HttpMethod.Get, agent.BaseUrl + "/api/v1/health") { Headers = { Host = "example.com" } };
            using (var r = await http.SendAsync(badHost))
                Assert.Equal(HttpStatusCode.Forbidden, r.StatusCode);
        }
        finally { TryDelete(dir); }
    }

    [Fact]
    public async Task TrustedOrigin_CorsPreflightProtectedApiAndWsTickets()
    {
        var dir = TempDir();
        try
        {
            await using var agent = await AgentProcessHost.StartAsync(dir, Trusted).WaitAsync(Start);
            using var http = Client(agent);
            using (var pre = await Preflight(http, Trusted, "POST", ChromePreflightHeaders))
            {
                Assert.Equal(HttpStatusCode.NoContent, pre.StatusCode);
                Assert.Equal(Trusted, pre.Headers.GetValues("Access-Control-Allow-Origin").Single());
                Assert.Contains("Origin", pre.Headers.GetValues("Vary"));
                Assert.Equal("GET, POST, DELETE", pre.Headers.GetValues("Access-Control-Allow-Methods").Single());
                Assert.Equal(
                    "Content-Type, X-OTP-Console, Idempotency-Key",
                    pre.Headers.GetValues("Access-Control-Allow-Headers").Single());
                Assert.False(pre.Headers.Contains("Access-Control-Allow-Credentials"));
            }
            foreach (var bad in new[] { "PATCH", "Authorization" })
            {
                using var pre = bad == "PATCH"
                    ? await Preflight(http, Trusted, "PATCH", "content-type")
                    : await Preflight(http, Trusted, "POST", "authorization");
                Assert.Equal(HttpStatusCode.Forbidden, pre.StatusCode);
            }
            foreach (var o in new[] { "https://school.example.evil", "http://school.example", "https://school.example:9" })
            {
                using var r = await Send(http, HttpMethod.Get, "api/v1/devices", o, "1");
                Assert.Equal(HttpStatusCode.Forbidden, r.StatusCode);
            }
            using (var r = await Send(http, HttpMethod.Get, "api/v1/devices", Trusted, null))
            {
                Assert.Equal(HttpStatusCode.Unauthorized, r.StatusCode);
                Assert.Equal(Trusted, r.Headers.GetValues("Access-Control-Allow-Origin").Single());
            }
            using (var r = await Send(http, HttpMethod.Post, "api/v1/auth/ws-ticket", "https://evil.example"))
                Assert.Equal(HttpStatusCode.Forbidden, r.StatusCode);

            var ticket = await Ticket(http, Trusted);
            using (var ws = await Connect(agent, Trusted))
            {
                await WsSend(ws, $"{{\"ticket\":\"{ticket}\"}}");
                await AssertWsReady(ws);
            }
            var localTicket = await Ticket(http, null);
            using (var ws = await Connect(agent, Trusted))
            {
                await WsSend(ws, $"{{\"ticket\":\"{localTicket}\"}}");
                await AssertWsRejected(ws);
            }
            await AssertWsUpgradeRejected(agent, "https://evil.example");
            using (var ws2 = await Connect(agent, Trusted))
            {
                await WsSend(ws2, $"{{\"ticket\":\"{ticket}\"}}");
                await AssertWsRejected(ws2);
            }
        }
        finally { TryDelete(dir); }
    }

    private static string TempDir() => Path.Combine(Path.GetTempPath(), "otp-pair-" + Guid.NewGuid().ToString("N"));

    private static HttpClient Client(AgentProcessHost a) =>
        new() { BaseAddress = new Uri(a.BaseUrl + "/"), Timeout = TimeSpan.FromSeconds(15) };

    private static Task<HttpResponseMessage> Send(HttpClient c, HttpMethod m, string path, string? origin, string? console = "1")
    {
        var req = new HttpRequestMessage(m, path);
        if (origin is not null) req.Headers.TryAddWithoutValidation("Origin", origin);
        if (console is not null) req.Headers.TryAddWithoutValidation("X-OTP-Console", console);
        return c.SendAsync(req);
    }

    private static Task<HttpResponseMessage> Preflight(HttpClient c, string origin, string method, string headers)
    {
        var req = new HttpRequestMessage(HttpMethod.Options, "api/v1/devices");
        req.Headers.TryAddWithoutValidation("Origin", origin);
        req.Headers.TryAddWithoutValidation("Access-Control-Request-Method", method);
        req.Headers.TryAddWithoutValidation("Access-Control-Request-Headers", headers);
        return c.SendAsync(req);
    }

    private static async Task<string> Ticket(HttpClient c, string? origin)
    {
        using var r = await Send(c, HttpMethod.Post, "api/v1/auth/ws-ticket", origin);
        r.EnsureSuccessStatusCode();
        using var doc = await JsonDocument.ParseAsync(await r.Content.ReadAsStreamAsync());
        return doc.RootElement.GetProperty("ticket").GetString()!;
    }

    private static async Task<ClientWebSocket> Connect(AgentProcessHost a, string origin)
    {
        var ws = new ClientWebSocket();
        ws.Options.SetRequestHeader("Origin", origin);
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        await ws.ConnectAsync(EventsUri(a), cts.Token);
        return ws;
    }

    private static async Task AssertWsUpgradeRejected(AgentProcessHost a, string origin)
    {
        using var ws = new ClientWebSocket();
        ws.Options.SetRequestHeader("Origin", origin);
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        await Assert.ThrowsAsync<WebSocketException>(() => ws.ConnectAsync(EventsUri(a), cts.Token));
    }

    private static Uri EventsUri(AgentProcessHost a) =>
        new(a.BaseUrl.Replace("http://", "ws://", StringComparison.OrdinalIgnoreCase) + "/api/v1/events");

    private static async Task AssertWsReady(ClientWebSocket ws)
    {
        var text = await WsRecvText(ws, WsIo);
        using var doc = JsonDocument.Parse(text);
        Assert.Equal("ready", doc.RootElement.GetProperty("type").GetString());
    }

    private static async Task AssertWsRejected(ClientWebSocket ws)
    {
        using var cts = new CancellationTokenSource(WsIo);
        var buf = new byte[4096];
        var result = await ws.ReceiveAsync(buf, cts.Token);
        if (result.MessageType == WebSocketMessageType.Text)
        {
            var text = Encoding.UTF8.GetString(buf, 0, result.Count);
            if (text.Contains("ready", StringComparison.Ordinal))
                throw new Xunit.Sdk.XunitException("Handshake must not receive ready.");
        }
        Assert.Equal(WebSocketMessageType.Close, result.MessageType);
        Assert.Equal(WebSocketCloseStatus.PolicyViolation, result.CloseStatus);
    }

    private static async Task WsSend(ClientWebSocket ws, string text)
    {
        var b = Encoding.UTF8.GetBytes(text);
        await ws.SendAsync(b, WebSocketMessageType.Text, true, CancellationToken.None);
    }

    private static async Task<string> WsRecvText(ClientWebSocket ws, TimeSpan t)
    {
        using var cts = new CancellationTokenSource(t);
        var buf = new byte[8192];
        using var ms = new MemoryStream();
        WebSocketReceiveResult r;
        do
        {
            r = await ws.ReceiveAsync(buf, cts.Token);
            if (r.MessageType == WebSocketMessageType.Close)
                throw new InvalidOperationException("Unexpected close before text frame.");
            ms.Write(buf, 0, r.Count);
        } while (!r.EndOfMessage);
        return Encoding.UTF8.GetString(ms.ToArray());
    }

    private static void TryDelete(string path)
    {
        try { if (Directory.Exists(path)) Directory.Delete(path, recursive: true); } catch { }
    }
}
