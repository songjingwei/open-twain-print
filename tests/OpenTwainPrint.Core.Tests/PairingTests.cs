using System.Diagnostics;
using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Net.Http.Json;
using System.Net.WebSockets;
using System.Text.Json;
using Xunit;

namespace OpenTwainPrint.Core.Tests;

public sealed class PairingTests : IAsyncLifetime
{
    private const string A = "https://school.example:8443";
    private const string B = "https://school.example";
    private readonly string _dir = Directory.CreateTempSubdirectory("otp-agent-").FullName;
    private Process _agent = null!;
    private HttpClient _http = null!;

    public Task InitializeAsync() => Start();

    private string? _pinnedCertificate;

    private async Task Start(int seconds = 300, bool https = false)
    {
        var dotnet = Path.Combine(System.Runtime.InteropServices.RuntimeEnvironment.GetRuntimeDirectory(),
            "..", "..", "..", OperatingSystem.IsWindows() ? "dotnet.exe" : "dotnet");
        var start = new ProcessStartInfo(dotnet, "OpenTwainPrint.Agent.dll")
        {
            WorkingDirectory = AppContext.BaseDirectory, RedirectStandardOutput = true,
            Environment =
            {
                ["OTP_DATA_DIR"] = _dir, ["OTP_CODE_SECONDS"] = seconds.ToString(),
                ["OTP_SESSION_SECONDS"] = seconds.ToString(),
                ["Kestrel__Endpoints__Test__Url"] = "http://127.0.0.1:0",
                ["Logging__LogLevel__Default"] = "Warning",
                ["Logging__LogLevel__Microsoft.Hosting.Lifetime"] = "Information"
            }
        };
        if (https)
        {
            using var key = RSA.Create(2048);
            var csr = new CertificateRequest("CN=localhost", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            var san = new SubjectAlternativeNameBuilder();
            san.AddIpAddress(IPAddress.Loopback);
            csr.CertificateExtensions.Add(san.Build());
            using var cert = csr.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-1), DateTimeOffset.UtcNow.AddHours(1));
            _pinnedCertificate = cert.Thumbprint;
            var path = Path.Combine(_dir, "test.pfx");
            File.WriteAllBytes(path, cert.Export(X509ContentType.Pfx, "fixture"));
            start.Environment["Kestrel__Endpoints__Test__Url"] = "https://127.0.0.1:0";
            start.Environment["Kestrel__Endpoints__Test__Certificate__Path"] = path;
            start.Environment["Kestrel__Endpoints__Test__Certificate__Password"] = "fixture";
        }
        _agent = Process.Start(start)!;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        while (await _agent.StandardOutput.ReadLineAsync(timeout.Token) is { } line)
        {
            const string marker = "Now listening on: ";
            if (!line.Contains(marker)) continue;
            var handler = new HttpClientHandler();
            if (https) handler.ServerCertificateCustomValidationCallback = (_, cert, _, _) => cert?.Thumbprint == _pinnedCertificate;
            _http = new HttpClient(handler) { BaseAddress = new Uri(line.Split(marker)[1] + "/api/v1/") };
            _ = _agent.StandardOutput.ReadToEndAsync();
            return;
        }
        throw new Exception("Agent failed to start");
    }

    private async Task Stop()
    {
        _http.Dispose();
        _agent.Kill();
        await _agent.WaitForExitAsync();
        _agent.Dispose();
    }

    public async Task DisposeAsync()
    {
        await Stop();
        // The OS can still be releasing SQLite file handles just after a forced exit.
        for (var attempt = 0; ; attempt++)
        {
            try { Directory.Delete(_dir, true); return; }
            catch (IOException) when (attempt < 20) { await Task.Delay(100); }
        }
    }

    private async Task<HttpResponseMessage> Send(string path, int status, string? origin = null, string? token = null,
        object? json = null, bool console = false, string? method = null, Action<HttpRequestMessage>? configure = null)
    {
        using var request = new HttpRequestMessage(new HttpMethod(method ?? (json == null ? "GET" : "POST")), path);
        if (origin != null) request.Headers.Add("Origin", origin);
        if (token != null) request.Headers.Add("Authorization", "Bearer " + token);
        if (console) request.Headers.Add("X-OTP-Console", "1");
        if (json != null) request.Content = JsonContent.Create(json);
        configure?.Invoke(request);
        var response = await _http.SendAsync(request);
        Assert.True(status == (int)response.StatusCode, $"{path} expected {status}, got {response.StatusCode} {await response.Content.ReadAsStringAsync()}");
        return response;
    }

    private static async Task<JsonElement> Body(Task<HttpResponseMessage> response) =>
        await (await response).Content.ReadFromJsonAsync<JsonElement>();

    private async Task<string> Grant(string origin, bool scan = true, bool print = false)
    {
        var result = await Body(Send("auth/origins", 200, console: true, json: new { origin, scan, print, confirm = true }));
        Assert.EndsWith("Z", result.GetProperty("expiresAt").GetString());
        return result.GetProperty("code").GetString()!;
    }

    private async Task<string> Pair(string origin, string code)
    {
        var result = await Body(Send("auth/pair", 200, origin, json: new { code }));
        Assert.Equal(origin, result.GetProperty("origin").GetString());
        Assert.EndsWith("Z", result.GetProperty("expiresAt").GetString());
        return result.GetProperty("accessToken").GetString()!;
    }

    [Fact]
    public async Task AccessBoundary()
    {
        var health = await Send("health", 200);
        Assert.Equal("DENY", health.Headers.GetValues("X-Frame-Options").Single());
        await Send("health", 403, configure: r => r.Headers.Host = "localhost:1");
        await Send("health", 403, configure: r => r.Headers.Host = "attacker.test:" + _http.BaseAddress!.Port);
        await Send("auth/origins", 401);
        await Send("auth/origins", 403, "null", console: true);
        await Send("auth/origins", 400, console: true, json: new { origin = A, scan = true, print = false });
        foreach (var origin in new[] { "http://school.example", "https://*.example", A + "/", A + "?q", A + "#x", "https://u@school.example" })
            await Send("auth/origins", 400, console: true, json: new { origin, scan = true, print = false, confirm = true });
        await Send("auth/pair", 403, A, json: new { code = "123" });
        var code = await Grant(A);
        await Send("auth/pair", 403, B, json: new { code });
        await Send("auth/pair", 403, console: true, json: new { code });
        await Grant(B);
        await Send("auth/pair", 401, B, json: new { code });
        await Send("auth/origins", 403, A, console: true);
        await Send("health", 401, A);
        await Send("devices", 403, A, console: true);
        await Send("devices", 403, A + "/");
        var preflight = await Send("scan/jobs", 204, A, method: "OPTIONS", configure: r =>
        {
            r.Headers.Add("Access-Control-Request-Method", "POST");
            r.Headers.Add("Access-Control-Request-Headers", "authorization, content-type, idempotency-key");
        });
        Assert.Equal(A, preflight.Headers.GetValues("Access-Control-Allow-Origin").Single());
        await Send("devices", 403, A, method: "OPTIONS", configure: r =>
        {
            r.Headers.Add("Access-Control-Request-Method", "GET");
            r.Headers.Add("Access-Control-Request-Headers", "X-OTP-Console");
        });
        var token = await Pair(A, code);
        await Send("auth/pair", 401, A, json: new { code });
        await Send("auth/origins", 403, A, token);
        await Send("health", 401, B, token);
        await Send("health", 403, token: token);
        await Send("health", 200, A, token);
        var devices = await Body(Send("devices/discover", 200, A, token, method: "POST"));
        Assert.Equal(2, devices.EnumerateArray().Count(d => d.GetProperty("mock").GetBoolean()));
        Assert.All(devices.EnumerateArray(), d =>
        {
            Assert.True(d.GetProperty("canScan").GetBoolean());
            Assert.False(d.GetProperty("canPrint").GetBoolean());
        });
        await Send("devices/mock-printer/status", 404, A, token);
        var consoleDevices = await Body(Send("devices", 200, console: true));
        var queues = consoleDevices.EnumerateArray().Where(d => d.GetProperty("discoveryOnly").GetBoolean()).ToArray();
        var enabled = consoleDevices.EnumerateArray().Where(d => !d.GetProperty("mock").GetBoolean() &&
            d.GetProperty("canPrint").GetBoolean()).ToArray();
        foreach (var queue in queues.Concat(enabled))
        {
            var id = queue.GetProperty("deviceId").GetString();
            await Send($"devices/{id}/status", 404, A, token);
            await Send($"devices/{id}/capabilities", 404, A, token);
        }
        var caps = await Body(Send("devices/mock-01/capabilities", 200, A, token));
        Assert.Empty(caps.GetProperty("paperTrays").EnumerateArray());
        Assert.False(caps.TryGetProperty("printOptions", out _));
        Assert.False(caps.TryGetProperty("printPaperSizes", out _));
        var scanSizes = caps.GetProperty("scanPaperSizes");
        Assert.Equal("mock", scanSizes.GetProperty("source").GetString());
        Assert.Equal(scanSizes.GetRawText(), caps.GetProperty("scanSources")[0].GetProperty("paperSizes").GetRawText());
        Assert.Contains(scanSizes.GetProperty("sizes").EnumerateArray(), s => s.GetProperty("name").GetString() == "A4");
        Assert.NotEmpty(scanSizes.GetProperty("customRanges").EnumerateArray());
        Assert.Equal(1, caps.GetProperty("jpegQualityRange").GetProperty("min").GetInt32());
        Assert.Equal(100, caps.GetProperty("jpegQualityRange").GetProperty("max").GetInt32());
        await Send("PRINT/JOBS/", 403, A, token);
        await Send("print/jobs", 403, A, token, method: "POST");
        var replaced = await Grant(A, false, true);
        await Send("devices", 401, A, token);
        var print = await Pair(A, replaced);
        await Send("scan/jobs", 403, A, print);
        await Send("print/jobs", 200, A, print);
        await Send("devices/mock-scanner/capabilities", 404, A, print);
        var printCaps = await Body(Send("devices/mock-01/capabilities", 200, A, print));
        Assert.False(printCaps.TryGetProperty("scanSources", out _));
        Assert.False(printCaps.TryGetProperty("scanPaperSizes", out _));
        var printSizes = printCaps.GetProperty("printPaperSizes");
        Assert.Contains(printSizes.GetProperty("sizes").EnumerateArray(), s => s.GetProperty("name").GetString() == "A5");
        Assert.NotEmpty(printSizes.GetProperty("customRanges").EnumerateArray());
        Assert.False(printCaps.TryGetProperty("jpegQualityRange", out _));
        Assert.Equal(new[] { "byPassTray", "tray-1" }, printCaps.GetProperty("paperTrays").Deserialize<string[]>());
        var settings = printCaps.GetProperty("printOptions");
        Assert.Equal(new[] { "none", "fit" }, settings.GetProperty("scalingModes").Deserialize<string[]>());
        Assert.Contains(settings.GetProperty("mediaSizes").EnumerateArray(), s =>
            s.GetProperty("widthMm").GetDouble() == 148 && s.GetProperty("heightMm").GetDouble() == 210);
        Assert.Equal(1, settings.GetProperty("copies").GetProperty("min").GetInt32());
        Assert.Equal(99, settings.GetProperty("copies").GetProperty("max").GetInt32());
        Assert.Equal(-10, settings.GetProperty("offsetMm").GetProperty("min").GetInt32());
        Assert.Equal(10, settings.GetProperty("offsetMm").GetProperty("max").GetInt32());
        Assert.Equal(new[] { false, true }, settings.GetProperty("duplex").Deserialize<bool[]>());
        Assert.Equal(new[] { true, false }, settings.GetProperty("color").Deserialize<bool[]>());
        var printDevices = await Body(Send("devices", 200, A, print));
        Assert.Equal(queues.Length + enabled.Length + 2, printDevices.GetArrayLength());
        foreach (var queue in enabled)
        {
            var id = queue.GetProperty("deviceId").GetString();
            var listed = Assert.Single(printDevices.EnumerateArray(), d => d.GetProperty("deviceId").GetString() == id);
            Assert.True(listed.GetProperty("canPrint").GetBoolean());
            Assert.False(listed.GetProperty("discoveryOnly").GetBoolean());
            var capabilities = await Body(Send($"devices/{id}/capabilities", 200, A, print));
            Assert.True(capabilities.TryGetProperty("printOptions", out _));
            Assert.Equal(JsonValueKind.Null, capabilities.GetProperty("mockPrintScenarios").ValueKind);
        }
        Assert.All(printDevices.EnumerateArray(), d => Assert.False(d.GetProperty("canScan").GetBoolean()));
        foreach (var scanner in devices.EnumerateArray().Where(d => !d.GetProperty("mock").GetBoolean()))
        {
            var id = scanner.GetProperty("deviceId").GetString();
            await Send($"devices/{id}/status", 404, A, print);
            await Send($"devices/{id}/capabilities", 404, A, print);
        }
        foreach (var queue in queues)
        {
            var id = queue.GetProperty("deviceId").GetString();
            var listed = Assert.Single(printDevices.EnumerateArray(), d => d.GetProperty("deviceId").GetString() == id);
            Assert.True(listed.GetProperty("discoveryOnly").GetBoolean());
            Assert.False(listed.GetProperty("canPrint").GetBoolean());
            var status = await Body(Send($"devices/{id}/status", 200, A, print));
            Assert.Equal(listed.GetProperty("status").GetString(), status.GetProperty("status").GetString());
            var queueCaps = await Body(Send($"devices/{id}/capabilities", 200, A, print));
            Assert.False(queueCaps.TryGetProperty("printOptions", out _));
            Assert.False(queueCaps.TryGetProperty("scanPaperSizes", out _));
            if (queueCaps.TryGetProperty("printPaperSizes", out var forms))
            {
                var sources = forms.TryGetProperty("sources", out var all) ? all.EnumerateArray().ToArray() : [forms];
                Assert.All(sources, source => Assert.Contains(source.GetProperty("source").GetString(),
                    new[] { "windowsDeviceCapabilities", "ipp" }));
                if (sources.Length > 1) Assert.Equal("mixed", forms.GetProperty("source").GetString());
                Assert.True(forms.GetProperty("sizes").GetArrayLength() + forms.GetProperty("customRanges").GetArrayLength() > 0);
                Assert.All(forms.GetProperty("sizes").EnumerateArray(), s =>
                {
                    Assert.False(string.IsNullOrWhiteSpace(s.GetProperty("name").GetString()));
                    Assert.True(s.GetProperty("widthMm").GetDouble() > 0 && s.GetProperty("heightMm").GetDouble() > 0);
                });
            }
            Assert.Equal(0, queueCaps.GetProperty("paperTrays").GetArrayLength());
            var blocked = await Body(Send("print/jobs", 409, A, print, method: "POST", configure: request =>
            {
                request.Headers.Add("Idempotency-Key", "discovery-only-" + id);
                request.Content = new MultipartFormDataContent
                {
                    { new StringContent(JsonSerializer.Serialize(new { deviceId = id })), "metadata" },
                    { new ByteArrayContent("%PDF-1.4\n"u8.ToArray()), "pdf", "test.pdf" },
                };
            }));
            Assert.Equal("device.discoveryOnly", blocked.GetProperty("error").GetProperty("code").GetString());
        }
        Assert.Empty((await Body(Send("print/jobs", 200, A, print))).EnumerateArray());
        Assert.True((await Send("auth/origins", 200, console: true)).Headers.CacheControl!.NoStore);
    }

    private async Task<string> Ticket(string origin, string token) =>
        (await Body(Send("auth/ws-ticket", 200, origin, token, method: "POST"))).GetProperty("ticket").GetString()!;

    private async Task<ClientWebSocket> Connect(string origin, string ticket)
    {
        var ws = new ClientWebSocket();
        ws.Options.SetRequestHeader("Origin", origin);
        if (_pinnedCertificate != null)
            ws.Options.RemoteCertificateValidationCallback = (_, cert, _, _) => cert?.GetCertHashString() == _pinnedCertificate;
        var uri = new UriBuilder(new Uri(_http.BaseAddress!, "events")) { Scheme = _pinnedCertificate == null ? "ws" : "wss" }.Uri;
        await ws.ConnectAsync(uri, CancellationToken.None);
        await ws.SendAsync(JsonSerializer.SerializeToUtf8Bytes(new { ticket }), WebSocketMessageType.Text, true, CancellationToken.None);
        return ws;
    }

    private static async Task<JsonElement> Receive(ClientWebSocket ws, bool closed = false)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(6));
        var bytes = new byte[16384];
        var frame = await ws.ReceiveAsync(new ArraySegment<byte>(bytes), timeout.Token);
        if (closed)
        {
            Assert.Equal(4401, (int?)frame.CloseStatus);
            return default;
        }
        Assert.Equal(WebSocketMessageType.Text, frame.MessageType);
        return JsonSerializer.Deserialize<JsonElement>(bytes.AsSpan(0, frame.Count));
    }

    private async Task<string> Scan(string origin, string token)
    {
        var job = await Body(Send("scan/jobs", 202, origin, token, new
        {
            deviceId = "mock-01", options = new { dpi = 150, colorMode = "color", paperSource = "feeder",
                pageSize = new { name = "A4" }, format = "jpeg", mockPages = 1, jpegQuality = 85 }
        }, configure: r => r.Headers.Add("Idempotency-Key", "shared-key")));
        return job.GetProperty("jobId").GetString()!;
    }

    [Fact]
    public async Task ConsoleAndHandshakeBoundary()
    {
        var local = _http.BaseAddress!.GetLeftPart(UriPartial.Authority);
        var events = new UriBuilder(new Uri(_http.BaseAddress!, "events")) { Scheme = "ws" }.Uri;
        await Send("devices", 200, local, console: true);
        await Send("devices", 403, local + "/extra", console: true);
        await Send("auth/origins", 403, console: true, configure: r => r.Headers.Add("Sec-Fetch-Site", "cross-site"));
        await Send("auth/origins", 415, local, console: true, method: "POST",
            configure: r => r.Content = new FormUrlEncodedContent(new Dictionary<string, string> { ["origin"] = A }));
        var ticket = (await Body(Send("auth/ws-ticket", 200, local, console: true, method: "POST"))).GetProperty("ticket").GetString()!;
        foreach (var (origin, query) in new[] { ("", ""), (A, ""), (local, "?ticket=" + ticket), (local, "?access_token=secret") })
        {
            using var refused = new ClientWebSocket();
            if (origin.Length > 0) refused.Options.SetRequestHeader("Origin", origin);
            await Assert.ThrowsAsync<WebSocketException>(() => refused.ConnectAsync(new Uri(events + query), CancellationToken.None));
        }
        using var localSocket = await Connect(local, ticket);
        Assert.Equal("ready", (await Receive(localSocket)).GetProperty("type").GetString());
        var token = await Pair(A, await Grant(A));
        using var bearerFrame = await Connect(A, token);
        await Receive(bearerFrame, true);
        await Send("devices?access_token=" + token, 401, A);
        await Send("devices", 403, A, token, console: true);
        await Send("auth/revoke", 403, A, token, new { origin = A, confirm = true });
    }

    [Fact]
    public async Task SubjectsTicketsAndRevocation()
    {
        var a = await Pair(A, await Grant(A));
        var b = await Pair(B, await Grant(B));
        var ticket = await Ticket(A, a);
        using var first = await Connect(A, ticket);
        Assert.Equal("ready", (await Receive(first)).GetProperty("type").GetString());
        using var replay = await Connect(A, ticket);
        await Receive(replay, true);
        using var wrong = await Connect(B, await Ticket(A, a));
        await Receive(wrong, true);
        using var second = await Connect(B, await Ticket(B, b));
        await Receive(second);
        var id = await Scan(A, a);
        Assert.Equal(id, await Scan(A, a));
        Assert.Empty((await Body(Send("scan/jobs", 200, B, b))).EnumerateArray());
        Assert.Empty((await Body(Send("scan/jobs", 200, console: true))).EnumerateArray());
        await Send($"scan/jobs/{id}", 404, B, b, method: "DELETE");
        string? page = null;
        while (page == null)
        {
            var ev = await Receive(first);
            Assert.Equal(id, ev.GetProperty("jobId").GetString());
            if (ev.GetProperty("type").GetString() == "scan.pageCompleted") page = ev.GetProperty("pageId").GetString();
        }
        foreach (var suffix in new[] { "", "/pages", "/pages/" + page })
        {
            await Send($"scan/jobs/{id}{suffix}", 404, B, b);
            await Send($"scan/jobs/{id}{suffix}", 200, A, a);
        }
        var other = await Scan(B, b);
        Assert.NotEqual(id, other);
        Assert.Equal(other, (await Receive(second)).GetProperty("jobId").GetString());
        using var live = await Connect(A, await Ticket(A, a));
        await Receive(live);
        await Send("auth/revoke", 200, console: true, json: new { origin = A, confirm = true });
        await Receive(live, true);
        Assert.False((await Send("devices", 403, A, a)).Headers.Contains("Access-Control-Allow-Origin"));
        await Send("devices", 200, B, b);
        await Stop();
        await Start();
        Assert.Single((await Body(Send("auth/origins", 200, console: true))).EnumerateArray());
        await Send("devices", 401, B, b);
        Assert.Equal(other, await Scan(B, await Pair(B, await Grant(B))));
    }

    [Fact]
    public async Task HttpsPrintAndPermissionChange()
    {
        await Stop();
        await Start(https: true);
        var token = await Pair(A, await Grant(A, false, true));
        var other = await Pair(B, await Grant(B, false, true));
        using var ws = await Connect(A, await Ticket(A, token));
        await Receive(ws);
        Task<JsonElement> Submit(int copies, int status) => Body(Send("print/jobs", status, A, token, method: "POST", configure: r =>
        {
            r.Headers.Add("Idempotency-Key", "print-test");
            var metadata = new { deviceId = "mock-printer", options = new {
                paperTray = "tray-1", mediaSize = new { widthMm = 148, heightMm = 210 },
                scaling = "fit", offsetMm = new { x = -10, y = 1.5 }, copies, duplex = true, color = false,
                mockScenario = "outOfPaper" } };
            r.Content = new MultipartFormDataContent
            {
                { JsonContent.Create(metadata), "metadata" },
                { new ByteArrayContent("%PDF-1.4\n%test\n"u8.ToArray()), "pdf", "mock.pdf" }
            };
        }));
        Assert.Equal("device.capabilityMismatch", (await Submit(100, 400)).GetProperty("error").GetProperty("code").GetString());
        var result = await Submit(2, 202);
        var id = result.GetProperty("jobId").GetString();
        Assert.Equal(id, (await Receive(ws)).GetProperty("jobId").GetString());
        await Send($"print/jobs/{id}/resume", 404, B, other, method: "POST");
        await Send($"print/jobs/{id}", 404, B, other, method: "DELETE");
        using var live = await Connect(A, await Ticket(A, token));
        await Receive(live);
        var unused = await Ticket(A, token);
        await Grant(A);
        await Receive(live, true);
        using var invalid = await Connect(A, unused);
        await Receive(invalid, true);
        await Send("devices", 401, A, token);
    }

    [Fact]
    public async Task Expiration()
    {
        await Stop();
        await Start(2);
        var a = await Pair(A, await Grant(A));
        var code = await Grant(B);
        using var socket = await Connect(A, await Ticket(A, a));
        await Receive(socket);
        await Receive(socket, true);
        await Send("devices", 401, A, a);
        await Task.Delay(200);
        await Send("auth/pair", 401, B, json: new { code });
    }
}
