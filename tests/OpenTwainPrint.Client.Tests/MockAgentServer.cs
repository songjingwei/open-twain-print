using System.Collections.Concurrent;
using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;

namespace OpenTwainPrint.Client.Tests;

/// <summary>In-process loopback Agent stand-in (HTTP + WS). No hardware.</summary>
internal sealed class MockAgentServer : IAsyncDisposable
{
    private readonly HttpListener _listener = new();
    private readonly CancellationTokenSource _cts = new();
    private readonly ConcurrentBag<WebSocket> _sockets = [];
    private Task? _loop;
    private readonly WebApplication? _events;

    public Uri Origin { get; }
    public ConcurrentQueue<string> Requests { get; } = new();
    public string? LastIdempotencyKey { get; private set; }
    public string? LastScanBody { get; private set; }
    public string? LastPrintMetadata { get; private set; }
    public int ScanPosts { get; private set; }

    public MockAgentServer(bool eventsOnly = false)
    {
        // HttpListener's WebSocket upgrade is platform dependent. Exercise the
        // same Kestrel transport as the real Agent, with a kernel-assigned port.
        if (eventsOnly)
        {
            var builder = WebApplication.CreateSlimBuilder();
            builder.Logging.ClearProviders();
            _events = builder.Build();
            _events.Urls.Add("http://127.0.0.1:0");
            _events.UseWebSockets();
            _events.Run(async context =>
            {
                if (context.Request.Path != "/api/v1/events" || !context.WebSockets.IsWebSocketRequest)
                {
                    context.Response.StatusCode = 404;
                    return;
                }
                using var socket = await context.WebSockets.AcceptWebSocketAsync();
                _sockets.Add(socket);
                await ServeSocketAsync(socket, context.RequestAborted);
            });
            _events.Start();
            Origin = new Uri(_events.Urls.Single());
            return;
        }

        var port = GetFreePort();
        Origin = new Uri($"http://127.0.0.1:{port}/");
        _listener.Prefixes.Add(Origin.ToString());
        _listener.Start();
        _loop = Task.Run(() => ListenAsync(_cts.Token));
    }

    public async Task PublishAsync(string json)
    {
        var bytes = Encoding.UTF8.GetBytes(json);
        foreach (var socket in _sockets)
        {
            if (socket.State == WebSocketState.Open)
                await socket.SendAsync(bytes, WebSocketMessageType.Text, true, CancellationToken.None);
        }
    }

    public Task DropSocketsAsync()
    {
        // Abort instead of CloseAsync: a close handshake deadlocks with the client's ReceiveAsync.
        foreach (var socket in _sockets)
        {
            try { socket.Abort(); } catch { }
        }
        return Task.CompletedTask;
    }

    private async Task ListenAsync(CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            HttpListenerContext ctx;
            try { ctx = await _listener.GetContextAsync().WaitAsync(token); }
            catch { return; }
            _ = Task.Run(() => HandleAsync(ctx, token));
        }
    }

    private async Task HandleAsync(HttpListenerContext ctx, CancellationToken token)
    {
        var path = ctx.Request.Url?.AbsolutePath ?? "";
        var method = ctx.Request.HttpMethod;
        Requests.Enqueue(method + " " + path);
        try
        {
            if (path == "/api/v1/health" && method == "GET")
            {
                await WriteJson(ctx, 200, """{"status":"ok","mode":"mock"}""");
                return;
            }

            if (path == "/api/v1/devices" && method == "GET")
            {
                await WriteJson(ctx, 200, """[{"deviceId":"mock-01","name":"Mock","status":"online","mock":true,"canScan":true,"canPrint":true}]""");
                return;
            }

            if (path == "/api/v1/devices/discover" && method == "POST")
            {
                await WriteJson(ctx, 200, """[{"deviceId":"mock-01","name":"Mock","status":"online","mock":true,"canScan":true,"canPrint":true}]""");
                return;
            }

            if (path == "/api/v1/devices/mock-01/status" && method == "GET")
            {
                await WriteJson(ctx, 200, """{"deviceId":"mock-01","name":"Mock","status":"idle","mock":true,"canScan":true,"canPrint":true,"telemetry":{"observedAt":"2026-01-01T00:00:00.000Z","source":"ipp","live":true,"reasons":["media-empty-report"],"queueDepth":1,"localQueueDepth":0,"feederHasPaper":true,"acceptingJobs":true,"trays":[{"id":"byPassTray","name":"BypassTray","hasPaper":true,"level":200,"capacity":100}],"supplies":[{"name":"Black","percent":80}]}}""");
                return;
            }

            if (path == "/api/v1/devices/mock-01/capabilities" && method == "GET")
            {
                await WriteJson(ctx, 200, """{"dpi":[300],"colorModes":["grayscale"],"paperSources":["feeder"],"pageSizes":["A4"],"formats":["jpeg"],"paperTrays":["byPassTray"],"maxPages":50}""");
                return;
            }

            if (path == "/api/v1/scan/jobs" && method == "POST")
            {
                ScanPosts++;
                LastIdempotencyKey = ctx.Request.Headers["Idempotency-Key"];
                using var reader = new StreamReader(ctx.Request.InputStream, ctx.Request.ContentEncoding);
                LastScanBody = await reader.ReadToEndAsync(token);
                await WriteJson(ctx, 202, """{"jobId":"scan-1","kind":"scan","deviceId":"mock-01","status":"accepted","revision":1,"pageCount":0,"createdAt":"2026-03-22T08:00:00.000Z"}""");
                return;
            }

            if (path == "/api/v1/scan/jobs" && method == "GET")
            {
                await WriteJson(ctx, 200, """[{"jobId":"scan-1","deviceId":"mock-01","status":"accepted","revision":1,"pageCount":0,"createdAt":"2026-03-22T08:00:00.000Z"}]""");
                return;
            }

            if (path == "/api/v1/scan/jobs/scan-1" && method == "GET")
            {
                await WriteJson(ctx, 200, """{"jobId":"scan-1","deviceId":"mock-01","status":"completed","revision":4,"pageCount":1,"createdAt":"2026-03-22T08:00:00.000Z","progress":{"stage":"scanning","current":1,"total":null}}""");
                return;
            }

            if (path == "/api/v1/scan/jobs/scan-1" && method == "DELETE")
            {
                await WriteJson(ctx, 200, """{"jobId":"scan-1","kind":"scan","deviceId":"mock-01","status":"cancelled","revision":5,"pageCount":0,"createdAt":"2026-03-22T08:00:00.000Z"}""");
                return;
            }

            if (path == "/api/v1/scan/jobs/scan-1/purge" && method == "POST")
            {
                ctx.Response.StatusCode = 204;
                ctx.Response.Close();
                return;
            }

            if (path == "/api/v1/scan/jobs/scan-1/pages" && method == "GET")
            {
                await WriteJson(ctx, 200, """[{"pageId":"scan-1-page-0001","sequence":1}]""");
                return;
            }

            if (path == "/api/v1/scan/jobs/scan-1/pages/scan-1-page-0001" && method == "GET")
            {
                var jpeg = "jpeg-bytes"u8.ToArray();
                ctx.Response.StatusCode = 200;
                ctx.Response.ContentType = "image/jpeg";
                ctx.Response.ContentLength64 = jpeg.Length;
                await ctx.Response.OutputStream.WriteAsync(jpeg, token);
                ctx.Response.Close();
                return;
            }

            if (path == "/api/v1/print/jobs" && method == "POST")
            {
                LastIdempotencyKey = ctx.Request.Headers["Idempotency-Key"];
                using var reader = new StreamReader(ctx.Request.InputStream, ctx.Request.ContentEncoding);
                var body = await reader.ReadToEndAsync(token);
                LastPrintMetadata = body;
                await WriteJson(ctx, 202, """{"jobId":"print-1","kind":"print","deviceId":"mock-01","status":"accepted","revision":1,"pageCount":0,"createdAt":"2026-03-22T08:00:00.000Z"}""");
                return;
            }

            if (path == "/api/v1/print/jobs/print-1/tracking" && method == "GET")
            {
                await WriteJson(ctx, 200, """{"jobId":"print-1","source":"mock","externalJobId":null,"state":"processing","reasons":[],"impressionsCompleted":1,"impressionsTotal":null,"sheetsCompleted":1,"sheetsTotal":null,"observedAt":"2026-03-22T08:00:01.000Z","live":true}""");
                return;
            }

            if (path == "/api/v1/print/jobs/print-1/resume" && method == "POST")
            {
                await WriteJson(ctx, 200, """{"jobId":"print-1","deviceId":"mock-01","status":"running","revision":4,"pageCount":0,"createdAt":"2026-03-22T08:00:00.000Z","errorCode":null}""");
                return;
            }

            if (path == "/api/v1/missing" )
            {
                await WriteJson(ctx, 404, """{"error":{"code":"device.notFound","message":"Device was not found."}}""");
                return;
            }

            ctx.Response.StatusCode = 404;
            ctx.Response.Close();
        }
        catch
        {
            try { ctx.Response.Abort(); } catch { }
        }
    }

    private async Task ServeSocketAsync(WebSocket socket, CancellationToken token)
    {
        await socket.SendAsync(Encoding.UTF8.GetBytes("""{"type":"ready"}"""), WebSocketMessageType.Text, true, token);
        var buffer = new byte[4096];
        try
        {
            while (socket.State == WebSocketState.Open && !token.IsCancellationRequested)
            {
                var result = await socket.ReceiveAsync(buffer, token);
                if (result.MessageType == WebSocketMessageType.Close)
                    break;
                var text = Encoding.UTF8.GetString(buffer, 0, result.Count);
                if (text.Contains("\"type\":\"ping\"") || text.Contains("\"type\": \"ping\""))
                    await socket.SendAsync(Encoding.UTF8.GetBytes("""{"type":"pong"}"""), WebSocketMessageType.Text, true, token);
            }
        }
        catch (OperationCanceledException) { }
        catch (WebSocketException) { }
    }

    private static async Task WriteJson(HttpListenerContext ctx, int status, string json)
    {
        var bytes = Encoding.UTF8.GetBytes(json);
        ctx.Response.StatusCode = status;
        ctx.Response.ContentType = "application/json";
        ctx.Response.ContentLength64 = bytes.Length;
        await ctx.Response.OutputStream.WriteAsync(bytes);
        ctx.Response.Close();
    }

    private static int GetFreePort()
    {
        var listener = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }

    public async ValueTask DisposeAsync()
    {
        await _cts.CancelAsync();
        try { _listener.Stop(); } catch { }
        _listener.Close();
        foreach (var socket in _sockets)
        {
            try { socket.Abort(); } catch { }
            try { socket.Dispose(); } catch { }
        }
        if (_events is not null)
        {
            await _events.StopAsync();
            await _events.DisposeAsync();
        }
        if (_loop is not null)
        {
            try { await _loop.WaitAsync(TimeSpan.FromSeconds(2)); } catch { }
        }
        _cts.Dispose();
    }
}
