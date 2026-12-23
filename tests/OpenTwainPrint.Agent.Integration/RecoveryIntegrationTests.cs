using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using OpenTwainPrint.Core;
using Xunit;
using Xunit.Sdk;

namespace OpenTwainPrint.Agent.Integration;

public sealed class RecoveryIntegrationTests : IAsyncLifetime
{
    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
    };

    private string _dataDir = "";
    private AgentProcessHost _agent = null!;
    private HttpClient _http = null!;
    private string _origin = "";

    public async Task InitializeAsync()
    {
        _dataDir = Path.Combine(Path.GetTempPath(), "otp-it-" + Guid.NewGuid().ToString("N"));
        _agent = await AgentProcessHost.StartAsync(_dataDir);
        _origin = _agent.Origin;
        _http = new HttpClient { BaseAddress = new Uri(_agent.BaseUrl + "/") };
    }

    public async Task DisposeAsync()
    {
        _http.Dispose();
        await _agent.DisposeAsync();
        TryDeleteDataDir(_dataDir);
    }

    [Fact]
    public async Task PrintLookup_UnknownKey_404()
    {
        using var response = await ApiPostAsync("api/v1/print/jobs/lookup", null, Guid.NewGuid().ToString("N"));
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("job.notFound", (await ReadErrorAsync(response)).Code);
    }

    [Fact]
    public async Task PrintLookup_AfterSubmit_200SameJob()
    {
        var key = "lk-" + Guid.NewGuid().ToString("N");
        var submitted = await PostPrintAsync(key, Payloads.Pdf("a"), Payloads.PrintMeta());
        var lookedUp = await LookupPrintAsync(key);
        Assert.Equal(submitted.JobId, lookedUp.JobId);
    }

    [Fact]
    public async Task Print_LostResponseSameKeyRetry_SingleJob()
    {
        var key = "lost-" + Guid.NewGuid().ToString("N");
        var pdf = Payloads.Pdf("lost");
        var meta = Payloads.PrintMeta();
        await PostPrintDiscardBodyAsync(key, pdf, meta);
        var recovered = await LookupPrintAsync(key);
        var retry = await PostPrintAsync(key, pdf, meta);
        Assert.Equal(recovered.JobId, retry.JobId);
        var list = await ListPrintJobsAsync();
        Assert.Single(list);
        Assert.Equal(recovered.JobId, list[0].JobId);
    }

    [Fact]
    public async Task Print_SameKeyDifferentPdf_409()
    {
        var key = "conflict-" + Guid.NewGuid().ToString("N");
        var meta = Payloads.PrintMeta();
        var first = await PostPrintAsync(key, Payloads.Pdf("1"), meta);
        using var bad = await PostPrintRawAsync(key, Payloads.Pdf("2"), meta);
        Assert.Equal(HttpStatusCode.Conflict, bad.StatusCode);
        Assert.Equal("idempotency.conflict", (await ReadErrorAsync(bad)).Code);
        Assert.Equal(first.JobId, (await LookupPrintAsync(key)).JobId);
    }

    [Fact]
    public async Task Scan_WsGapAtPage20_HttpReconcileDedupeDownload()
    {
        HashSet<int> seen1;
        Job job;
        using (var ws1 = await OpenEventsAsync(TimeSpan.FromSeconds(15)))
        {
            var key = "scan50-" + Guid.NewGuid().ToString("N");
            job = await PostScanAsync(key, Payloads.Scan(50, "normal"));
            seen1 = await ReadScanPageEventsUntilSequenceAsync(ws1, job.JobId, 20, TimeSpan.FromSeconds(60));
            Assert.Contains(20, seen1);
            ws1.Abort();
        }

        var mid = await WaitForScanPageCountAsync(job.JobId, 21, TimeSpan.FromSeconds(90));
        Assert.True(mid.PageCount > 20, $"Expected HTTP pageCount > 20 after WS drop, got {mid.PageCount}.");
        Assert.True(seen1.Count < 50, "WS1 must miss notifications after disconnect (gap).");
        Assert.True(mid.PageCount < 50, "Open WS2 while scan is still running.");

        using (var ws2 = await OpenEventsAsync(TimeSpan.FromSeconds(15)))
        {
            var seen2 = await ReadScanPageEventsUntilSequenceAsync(ws2, job.JobId, 50, TimeSpan.FromSeconds(90));
            Assert.NotEmpty(seen2);
            Assert.Contains(50, seen2);
        }

        job = await WaitForScanStatusAsync(job.JobId, "completed", TimeSpan.FromSeconds(30));
        Assert.Equal(50, job.PageCount);

        var pages = await GetScanPagesAsync(job.JobId);
        Assert.Equal(50, pages.Length);
        Assert.Equal(50, pages.Select(p => p.PageId).Distinct().Count());
        Assert.Equal(Enumerable.Range(1, 50), pages.Select(p => p.Sequence).OrderBy(s => s));

        var bytes = await GetScanPageBytesAsync(job.JobId, pages.MinBy(p => p.Sequence)!.PageId);
        Assert.True(bytes.Length > 50 && bytes[0] == 0xFF && bytes[1] == 0xD8);
    }

    [Fact]
    public async Task Scan_Jam_KeepsReadablePagesBeforeFault()
    {
        const int fault = 5;
        var job = await PostScanAsync("jam-" + Guid.NewGuid().ToString("N"), Payloads.Scan(10, "jam", fault));
        job = await WaitForScanStatusAsync(job.JobId, "failed", TimeSpan.FromSeconds(60));
        Assert.Equal(JobErrorCodes.DevicePaperJam, job.ErrorCode);
        Assert.Equal(fault - 1, job.PageCount);
        var pages = await GetScanPagesAsync(job.JobId);
        Assert.Equal(fault - 1, pages.Length);
        var bytes = await GetScanPageBytesAsync(job.JobId, pages[0].PageId);
        Assert.True(bytes.Length > 50);
    }

    [Fact]
    public async Task Print_PausedKillRestart_UnknownNoResumeSameKeyHistory()
    {
        var key = "rst-" + Guid.NewGuid().ToString("N");
        var pdf = Payloads.Pdf("rst");
        var meta = Payloads.PrintMeta("outOfPaper");
        var job = await PostPrintAsync(key, pdf, meta);
        job = await WaitForPrintStatusAsync(job.JobId, "paused", TimeSpan.FromSeconds(90));
        Assert.Equal(JobErrorCodes.DeviceOutOfPaper, job.ErrorCode);

        _http.Dispose();
        _agent.Kill();
        await _agent.DisposeAsync();

        _agent = await AgentProcessHost.StartAsync(_dataDir);
        _origin = _agent.Origin;
        _http = new HttpClient { BaseAddress = new Uri(_agent.BaseUrl + "/") };

        job = await GetPrintAsync(job.JobId);
        Assert.Equal("unknown", job.Status);
        Assert.Equal(JobErrorCodes.PrintOutcomeUnknown, job.ErrorCode);

        using var resume = await ApiPostAsync($"api/v1/print/jobs/{job.JobId}/resume", null, null);
        Assert.Equal(HttpStatusCode.Conflict, resume.StatusCode);
        Assert.Equal("job.notResumable", (await ReadErrorAsync(resume)).Code);

        var same = await LookupPrintAsync(key);
        Assert.Equal(job.JobId, same.JobId);
        Assert.Equal("unknown", same.Status);
        Assert.Equal(job.JobId, (await PostPrintAsync(key, pdf, meta)).JobId);
    }

    private async Task<Job> PostScanAsync(string key, object body)
    {
        using var response = await ApiPostJsonAsync("api/v1/scan/jobs", body, key);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<Job>(Json))!;
    }

    private async Task PostPrintDiscardBodyAsync(string key, byte[] pdf, object meta)
    {
        using var response = await PostPrintRawAsync(key, pdf, meta);
        response.EnsureSuccessStatusCode();
    }

    private async Task<Job> PostPrintAsync(string key, byte[] pdf, object meta)
    {
        using var response = await PostPrintRawAsync(key, pdf, meta);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<Job>(Json))!;
    }

    private async Task<Job[]> ListPrintJobsAsync()
    {
        using var response = await ApiGetAsync("api/v1/print/jobs");
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<Job[]>(Json)) ?? [];
    }

    private async Task<HttpResponseMessage> PostPrintRawAsync(string key, byte[] pdf, object meta)
    {
        using var form = new MultipartFormDataContent();
        form.Add(new StringContent(JsonSerializer.Serialize(meta, Json), Encoding.UTF8, "application/json"), "metadata");
        var part = new ByteArrayContent(pdf);
        part.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
        form.Add(part, "pdf", "doc.pdf");
        var request = new HttpRequestMessage(HttpMethod.Post, "api/v1/print/jobs") { Content = form };
        ApplyHeaders(request, key);
        return await _http.SendAsync(request);
    }

    private async Task<Job> LookupPrintAsync(string key)
    {
        using var response = await ApiPostAsync("api/v1/print/jobs/lookup", null, key);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<Job>(Json))!;
    }

    private async Task<Job> GetPrintAsync(string jobId) => await GetJobAsync("print", jobId);

    private async Task<Job> GetJobAsync(string kind, string jobId)
    {
        using var response = await ApiGetAsync($"api/v1/{kind}/jobs/{jobId}");
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<Job>(Json))!;
    }

    private async Task<Page[]> GetScanPagesAsync(string jobId)
    {
        using var response = await ApiGetAsync($"api/v1/scan/jobs/{jobId}/pages");
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<Page[]>(Json)) ?? [];
    }

    private async Task<byte[]> GetScanPageBytesAsync(string jobId, string pageId)
    {
        using var response = await ApiGetAsync($"api/v1/scan/jobs/{jobId}/pages/{pageId}");
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadAsByteArrayAsync();
    }

    private async Task<Job> WaitForScanStatusAsync(string jobId, string status, TimeSpan timeout) =>
        await WaitForStatusAsync("scan", jobId, status, timeout);

    private async Task<Job> WaitForPrintStatusAsync(string jobId, string status, TimeSpan timeout) =>
        await WaitForStatusAsync("print", jobId, status, timeout);

    private async Task<Job> WaitForScanPageCountAsync(string jobId, int minPages, TimeSpan timeout)
    {
        var end = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < end)
        {
            var job = await GetJobAsync("scan", jobId);
            if (job.PageCount >= minPages) return job;
            await Task.Delay(200);
        }

        throw new XunitException($"scan {jobId} pageCount did not reach {minPages}");
    }

    private async Task<Job> WaitForStatusAsync(string kind, string jobId, string status, TimeSpan timeout)
    {
        var end = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < end)
        {
            var job = await GetJobAsync(kind, jobId);
            if (job.Status == status) return job;
            await Task.Delay(200);
        }

        var last = await GetJobAsync(kind, jobId);
        throw new XunitException($"Expected {status}, got {last.Status} ({kind}/{jobId}).");
    }

    private async Task<ClientWebSocket> OpenEventsAsync(TimeSpan connectTimeout)
    {
        var ws = new ClientWebSocket();
        ws.Options.SetRequestHeader("Origin", _origin);
        var uri = new Uri(_agent.BaseUrl.Replace("http://", "ws://", StringComparison.OrdinalIgnoreCase) + "/api/v1/events");
        using var cts = new CancellationTokenSource(connectTimeout);
        await ws.ConnectAsync(uri, cts.Token);
        var ticket = await CreateWsTicketAsync();
        await WsSendAsync(ws, $"{{\"ticket\":\"{ticket}\"}}");
        await WaitWsReadyAsync(ws);
        return ws;
    }

    private async Task<string> CreateWsTicketAsync()
    {
        using var response = await ApiPostAsync("api/v1/auth/ws-ticket", null, null);
        response.EnsureSuccessStatusCode();
        using var doc = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        return doc.RootElement.GetProperty("ticket").GetString()!;
    }

    private static async Task WaitWsReadyAsync(ClientWebSocket ws)
    {
        var end = DateTime.UtcNow.AddSeconds(15);
        while (DateTime.UtcNow < end)
        {
            try
            {
                var msg = await WsReceiveAsync(ws, TimeSpan.FromSeconds(5));
                using var doc = JsonDocument.Parse(msg);
                if (doc.RootElement.GetProperty("type").GetString() == "ready") return;
            }
            catch (TimeoutException)
            {
                /* keep waiting until outer deadline */
            }
        }

        throw new TimeoutException("WS ready not received.");
    }

    private static async Task<HashSet<int>> ReadScanPageEventsUntilSequenceAsync(
        ClientWebSocket ws, string jobId, int sequence, TimeSpan timeout)
    {
        var seen = new HashSet<int>();
        var end = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < end && !seen.Contains(sequence))
        {
            var msg = await WsReceiveAsync(ws, TimeSpan.FromSeconds(15));
            TryAddScanPage(msg, jobId, seen);
        }

        if (!seen.Contains(sequence))
            throw new TimeoutException($"Sequence {sequence} not seen on WS for {jobId}.");
        return seen;
    }

    private static void TryDeleteDataDir(string path)
    {
        try
        {
            if (!string.IsNullOrEmpty(path) && Directory.Exists(path))
                Directory.Delete(path, recursive: true);
        }
        catch
        {
            /* temp dir may be locked briefly */
        }
    }

    private static bool TryAddScanPage(string msg, string jobId, HashSet<int> seen)
    {
        using var doc = JsonDocument.Parse(msg);
        if (doc.RootElement.GetProperty("type").GetString() != "scan.pageCompleted") return false;
        if (doc.RootElement.GetProperty("jobId").GetString() != jobId) return false;
        seen.Add(doc.RootElement.GetProperty("sequence").GetInt32());
        return true;
    }

    private static async Task WsSendAsync(ClientWebSocket ws, string text)
    {
        var bytes = Encoding.UTF8.GetBytes(text);
        await ws.SendAsync(bytes, WebSocketMessageType.Text, true, CancellationToken.None);
    }

    private static async Task<string> WsReceiveAsync(ClientWebSocket ws, TimeSpan timeout)
    {
        if (ws.State is not (WebSocketState.Open or WebSocketState.CloseSent))
            throw new WebSocketException(WebSocketError.InvalidState, $"Receive not allowed in state {ws.State}.");

        using var cts = new CancellationTokenSource(timeout);
        var buffer = new byte[16 * 1024];
        using var ms = new MemoryStream();
        try
        {
            while (true)
            {
                var result = await ws.ReceiveAsync(buffer, cts.Token);
                if (result.MessageType == WebSocketMessageType.Close)
                    throw new WebSocketException(WebSocketError.ConnectionClosedPrematurely, "WebSocket closed by peer.");
                ms.Write(buffer, 0, result.Count);
                if (result.EndOfMessage) break;
            }
        }
        catch (OperationCanceledException)
        {
            throw new TimeoutException($"WebSocket receive timed out after {timeout.TotalSeconds:F0}s.");
        }

        return Encoding.UTF8.GetString(ms.ToArray());
    }

    private async Task<HttpResponseMessage> ApiPostJsonAsync(string path, object body, string? key)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, path)
        {
            Content = JsonContent.Create(body, options: Json),
        };
        ApplyHeaders(request, key);
        return await _http.SendAsync(request);
    }

    private async Task<HttpResponseMessage> ApiPostAsync(string path, HttpContent? content, string? key)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = content };
        ApplyHeaders(request, key);
        return await _http.SendAsync(request);
    }

    private async Task<HttpResponseMessage> ApiGetAsync(string path)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, path);
        ApplyHeaders(request, null);
        return await _http.SendAsync(request);
    }

    private void ApplyHeaders(HttpRequestMessage request, string? key)
    {
        request.Headers.TryAddWithoutValidation("X-OTP-Console", "1");
        request.Headers.TryAddWithoutValidation("Origin", _origin);
        if (!string.IsNullOrEmpty(key))
            request.Headers.TryAddWithoutValidation("Idempotency-Key", key);
    }

    private static async Task<(string Code, string Message)> ReadErrorAsync(HttpResponseMessage response)
    {
        using var doc = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        var err = doc.RootElement.GetProperty("error");
        return (err.GetProperty("code").GetString()!, err.GetProperty("message").GetString()!);
    }

    private static class Payloads
    {
        public static object Scan(int mockPages, string scenario, int? fault = null)
        {
            var options = new Dictionary<string, object>
            {
                ["dpi"] = 150,
                ["colorMode"] = "color",
                ["paperSource"] = "feeder",
                ["pageSize"] = new { name = "A4" },
                ["format"] = "jpeg",
                ["mockPages"] = mockPages,
                ["jpegQuality"] = 85,
                ["mockScenario"] = scenario,
            };
            if (fault is not null) options["mockFaultPage"] = fault.Value;
            return new { deviceId = "mock-01", options };
        }

        public static object PrintMeta(string scenario = "normal") => new
        {
            deviceId = "mock-01",
            options = new
            {
                paperTray = "byPassTray",
                mediaSize = new { widthMm = 210, heightMm = 297 },
                scaling = "none",
                offsetMm = new { x = 0, y = 0 },
                copies = 1,
                duplex = false,
                color = true,
                mockScenario = scenario,
            },
        };

        public static byte[] Pdf(string tag) => Encoding.UTF8.GetBytes($"%PDF-1.4\n%{tag}\n%%EOF\n");
    }
}
