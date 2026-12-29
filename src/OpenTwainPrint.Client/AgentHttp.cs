using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;

namespace OpenTwainPrint.Client;

internal sealed class AgentHttp(HttpClient http)
{
    public Task<HealthDto> HealthAsync(CancellationToken token) =>
        ReadAsync<HealthDto>(new HttpRequestMessage(HttpMethod.Get, Loopback.ApiPrefix + "/health"), token);

    public Task<VersionDto> VersionAsync(CancellationToken token) =>
        ReadAsync<VersionDto>(new HttpRequestMessage(HttpMethod.Get, Loopback.ApiPrefix + "/version"), token);

    public Task<AppUpdateCheckDto> UpdateAsync(CancellationToken token) =>
        ReadAsync<AppUpdateCheckDto>(new HttpRequestMessage(HttpMethod.Get, Loopback.ApiPrefix + "/update"), token);

    public Task<AppUpdateCheckDto> CheckUpdateAsync(CancellationToken token)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, Loopback.ApiPrefix + "/update/check");
        request.Headers.Add("X-OTP-Local", "1");
        return ReadAsync<AppUpdateCheckDto>(request, token);
    }

    public Task<AppUpdateApplyDto> ApplyUpdateAsync(CancellationToken token)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, Loopback.ApiPrefix + "/update/apply");
        request.Headers.Add("X-OTP-Local", "1");
        return ReadAsync<AppUpdateApplyDto>(request, token);
    }

    public async Task<bool> ProbeHealthAsync(CancellationToken token)
    {
        try
        {
            await HealthAsync(token).ConfigureAwait(false);
            return true;
        }
        catch
        {
            return false;
        }
    }

    public Task<DeviceDto[]> DevicesAsync(CancellationToken token) =>
        ReadAsync<DeviceDto[]>(new HttpRequestMessage(HttpMethod.Get, Loopback.ApiPrefix + "/devices"), token);

    public Task<DeviceDto[]> DiscoverAsync(CancellationToken token) =>
        ReadAsync<DeviceDto[]>(new HttpRequestMessage(HttpMethod.Post, Loopback.ApiPrefix + "/devices/discover"), token);

    public Task<CapabilitiesDto> CapabilitiesAsync(string deviceId, CancellationToken token) =>
        ReadAsync<CapabilitiesDto>(new HttpRequestMessage(
            HttpMethod.Get,
            Loopback.ApiPrefix + "/devices/" + Uri.EscapeDataString(deviceId) + "/capabilities"), token);

    public Task<DeviceDto> DeviceStatusAsync(string deviceId, CancellationToken token) =>
        ReadAsync<DeviceDto>(new HttpRequestMessage(
            HttpMethod.Get,
            Loopback.ApiPrefix + "/devices/" + Uri.EscapeDataString(deviceId) + "/status"), token);

    public async Task<JobDto[]> JobsAsync(JobKind kind, CancellationToken token)
    {
        var wire = JobKinds.ToWire(kind);
        var rows = await ReadAsync<JobDto[]>(new HttpRequestMessage(
            HttpMethod.Get, Loopback.ApiPrefix + "/" + wire + "/jobs"), token).ConfigureAwait(false);
        return rows.Select(row => WithKind(row, wire)).ToArray();
    }

    public async Task<JobDto> JobAsync(JobKind kind, string jobId, CancellationToken token)
    {
        var wire = JobKinds.ToWire(kind);
        var row = await ReadAsync<JobDto>(new HttpRequestMessage(
            HttpMethod.Get,
            Loopback.ApiPrefix + "/" + wire + "/jobs/" + Uri.EscapeDataString(jobId)), token).ConfigureAwait(false);
        return WithKind(row, wire);
    }

    public Task<ScanPageDto[]> PagesAsync(string jobId, CancellationToken token) =>
        ReadAsync<ScanPageDto[]>(new HttpRequestMessage(
            HttpMethod.Get,
            Loopback.ApiPrefix + "/scan/jobs/" + Uri.EscapeDataString(jobId) + "/pages"), token);

    public async Task<byte[]> PageBytesAsync(string jobId, string pageId, CancellationToken token)
    {
        using var response = await SendAsync(new HttpRequestMessage(
            HttpMethod.Get,
            Loopback.ApiPrefix + "/scan/jobs/" + Uri.EscapeDataString(jobId) +
            "/pages/" + Uri.EscapeDataString(pageId)), token).ConfigureAwait(false);
        await EnsureSuccessAsync(response, token).ConfigureAwait(false);
        return await response.Content.ReadAsByteArrayAsync(token).ConfigureAwait(false);
    }

    public async Task<JobDto> ScanJobAsync(ScanOptions options, string idempotencyKey, CancellationToken token)
    {
        var (deviceId, payload) = NormalizeScan(options);
        var body = new Dictionary<string, object?> { ["deviceId"] = deviceId, ["options"] = payload };
        var request = new HttpRequestMessage(HttpMethod.Post, Loopback.ApiPrefix + "/scan/jobs")
        {
            Content = JsonContent.Create(body, options: ClientJson.Options),
        };
        request.Headers.TryAddWithoutValidation("Idempotency-Key", idempotencyKey);
        var row = await ReadAsync<JobDto>(request, token).ConfigureAwait(false);
        return WithKind(row, JobKinds.Scan);
    }

    public async Task<JobDto> PrintJobAsync(Stream pdf, string fileName, PrintOptions options, string idempotencyKey, CancellationToken token)
    {
        var (deviceId, payload) = NormalizePrint(options);
        using var form = new MultipartFormDataContent();
        var metadata = JsonSerializer.Serialize(new Dictionary<string, object?> { ["deviceId"] = deviceId, ["options"] = payload }, ClientJson.Options);
        form.Add(new StringContent(metadata, Encoding.UTF8, "application/json"), "metadata");
        var pdfContent = new StreamContent(pdf);
        pdfContent.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
        form.Add(pdfContent, "pdf", fileName);
        var request = new HttpRequestMessage(HttpMethod.Post, Loopback.ApiPrefix + "/print/jobs") { Content = form };
        request.Headers.TryAddWithoutValidation("Idempotency-Key", idempotencyKey);
        var row = await ReadAsync<JobDto>(request, token).ConfigureAwait(false);
        return WithKind(row, JobKinds.Print);
    }

    public async Task<PresetSnapshotDto> PresetsAsync(string kind, string action, string? revision, object? config, CancellationToken token)
    {
        if (kind is not ("scan" or "print") || action is not ("read" or "replace" or "reset"))
            throw new ArgumentException("Invalid preset request.");
        using var request = new HttpRequestMessage(HttpMethod.Post, $"{Loopback.ApiPrefix}/presets/{kind}/{action}")
        {
            Content = JsonContent.Create(new { revision, config }, options: ClientJson.Options),
        };
        request.Headers.Add("X-OTP-Local", "1");
        return await ReadAsync<PresetSnapshotDto>(request, token).ConfigureAwait(false);
    }

    public async Task<CalibrationDto> CalibrationAsync(string action, PrintOptions options, CancellationToken token)
    {
        if (action is not ("read" or "save" or "delete")) throw new ArgumentException(nameof(action));
        var (deviceId, payload) = NormalizePrint(options);
        using var request = new HttpRequestMessage(HttpMethod.Post, Loopback.ApiPrefix + "/print/calibrations/" + action)
        {
            Content = JsonContent.Create(new { deviceId, options = payload }, options: ClientJson.Options),
        };
        request.Headers.Add("X-OTP-Local", "1");
        return await ReadAsync<CalibrationDto>(request, token).ConfigureAwait(false);
    }

    public Task<PrintTrackingDto> PrintTrackingAsync(string jobId, CancellationToken token) =>
        ReadAsync<PrintTrackingDto>(new HttpRequestMessage(
            HttpMethod.Get,
            Loopback.ApiPrefix + "/print/jobs/" + Uri.EscapeDataString(jobId) + "/tracking"), token);

    public async Task<JobDto> ResumePrintAsync(string jobId, CancellationToken token)
    {
        var row = await ReadAsync<JobDto>(new HttpRequestMessage(
            HttpMethod.Post,
            Loopback.ApiPrefix + "/print/jobs/" + Uri.EscapeDataString(jobId) + "/resume"), token).ConfigureAwait(false);
        return WithKind(row, JobKinds.Print);
    }

    public async Task<JobDto> CancelAsync(JobKind kind, string jobId, CancellationToken token)
    {
        var wire = JobKinds.ToWire(kind);
        var row = await ReadAsync<JobDto>(new HttpRequestMessage(
            HttpMethod.Delete,
            Loopback.ApiPrefix + "/" + wire + "/jobs/" + Uri.EscapeDataString(jobId)), token).ConfigureAwait(false);
        return WithKind(row, wire);
    }

    public async Task DeleteJobAsync(JobKind kind, string jobId, CancellationToken token)
    {
        var wire = JobKinds.ToWire(kind);
        using var response = await SendAsync(new HttpRequestMessage(
            HttpMethod.Post,
            Loopback.ApiPrefix + "/" + wire + "/jobs/" + Uri.EscapeDataString(jobId) + "/purge"), token).ConfigureAwait(false);
        await EnsureSuccessAsync(response, token).ConfigureAwait(false);
    }

    private static JobDto WithKind(JobDto row, string kind) =>
        string.IsNullOrEmpty(row.Kind) ? Clone(row, kind) : row;

    private static JobDto Clone(JobDto row, string kind) => new()
    {
        JobId = row.JobId,
        Kind = kind,
        DeviceId = row.DeviceId,
        Status = row.Status,
        Revision = row.Revision,
        PageCount = row.PageCount,
        CreatedAt = row.CreatedAt,
        ErrorCode = row.ErrorCode,
        Progress = row.Progress,
    };

    internal static (string DeviceId, Dictionary<string, object?> Options) NormalizeScan(ScanOptions options)
    {
        object pageSize;
        if (options.PageSize is null)
            pageSize = new Dictionary<string, string> { ["name"] = "A4" };
        else if (!string.IsNullOrEmpty(options.PageSize.Name) && options.PageSize.WidthMm is null && options.PageSize.HeightMm is null)
            pageSize = new Dictionary<string, string> { ["name"] = options.PageSize.Name };
        else
            pageSize = new Dictionary<string, object?>
            {
                ["widthMm"] = options.PageSize.WidthMm,
                ["heightMm"] = options.PageSize.HeightMm,
            };

        var payload = new Dictionary<string, object?>
        {
            ["dpi"] = options.Dpi ?? 300,
            ["colorMode"] = options.ColorMode ?? "grayscale",
            ["paperSource"] = options.PaperSource ?? "feeder",
            ["format"] = options.Format ?? "jpeg",
            ["jpegQuality"] = options.JpegQuality ?? 85,
            ["pageSize"] = pageSize,
        };
        if (options.PageLimit is int limit) payload["pageLimit"] = limit;
        if (options.Brightness is int brightness) payload["brightness"] = brightness;
        if (options.Contrast is int contrast) payload["contrast"] = contrast;
        if (options.AutoDeskew is bool deskew) payload["autoDeskew"] = deskew;
        if (options.AutoCrop is bool crop) payload["autoCrop"] = crop;
        if (options.SkipBlankPages is bool skip) payload["skipBlankPages"] = skip;
        return (options.DeviceId ?? Loopback.MockDeviceId, payload);
    }

    internal static (string DeviceId, Dictionary<string, object?> Options) NormalizePrint(PrintOptions options)
    {
        var payload = new Dictionary<string, object?>
        {
            ["paperTray"] = options.PaperTray ?? "byPassTray",
            ["mediaSize"] = options.MediaSize ?? new PrintMediaSize { WidthMm = 210, HeightMm = 297 },
            ["scaling"] = options.Scaling ?? "none",
            ["offsetMm"] = options.OffsetMm ?? new PrintOffsetMm { X = 0, Y = 0 },
            ["copies"] = options.Copies ?? 1,
            ["duplex"] = options.Duplex ?? false,
            ["color"] = options.Color ?? true,
        };
        if (options.DuplexEdge is string edge) payload["duplexEdge"] = edge;
        return (options.DeviceId ?? Loopback.MockDeviceId, payload);
    }

    private async Task<T> ReadAsync<T>(HttpRequestMessage request, CancellationToken token)
    {
        using var response = await SendAsync(request, token).ConfigureAwait(false);
        await EnsureSuccessAsync(response, token).ConfigureAwait(false);
        if (response.StatusCode == System.Net.HttpStatusCode.NoContent)
            return default!;
        var value = await response.Content.ReadFromJsonAsync<T>(ClientJson.Options, token).ConfigureAwait(false);
        return value ?? throw new OtpException((int)response.StatusCode, "http.empty", "Empty JSON body.");
    }

    private async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
    {
        request.Headers.CacheControl = new CacheControlHeaderValue { NoStore = true };
        return await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
    }

    private static async Task EnsureSuccessAsync(HttpResponseMessage response, CancellationToken token)
    {
        if (response.IsSuccessStatusCode)
            return;

        var status = (int)response.StatusCode;
        var code = "http." + status;
        var message = response.ReasonPhrase ?? "Request failed";
        try
        {
            var envelope = await response.Content.ReadFromJsonAsync<ErrorEnvelope>(ClientJson.Options, token).ConfigureAwait(false);
            if (!string.IsNullOrEmpty(envelope?.Error.Code))
            {
                code = envelope.Error.Code;
                if (!string.IsNullOrEmpty(envelope.Error.Message))
                    message = envelope.Error.Message;
            }
        }
        catch (JsonException)
        {
            // ignore malformed JSON
        }

        throw new OtpException(status, code, message);
    }
}
