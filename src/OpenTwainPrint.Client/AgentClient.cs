namespace OpenTwainPrint.Client;

public sealed record CalibrationDto(bool Found, double X, double Y);

public interface ICalibrationClient
{
    Task<CalibrationDto> CalibrationAsync(string action, PrintOptions options, CancellationToken token);
}

public sealed class AgentClient : IAgentClient, ICalibrationClient, IPresetClient, IDisposable
{
    private readonly HttpClient _httpClient;
    private readonly AgentHttp _http;
    private readonly IdempotencyStore _idempotency = new();
    private readonly AgentClientOptions _options;
    private readonly Uri _origin;

    public AgentClient(AgentClientOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        _options = options;
        _origin = Loopback.RequireLoopbackOrigin(options.BaseUrl);
        _httpClient = options.HttpHandler is { } handler
            ? new HttpClient(handler, disposeHandler: false)
            : new HttpClient(new SocketsHttpHandler
            {
                AllowAutoRedirect = false,
                UseCookies = false,
            });

        _httpClient.BaseAddress = _origin;
        _httpClient.Timeout = options.RequestTimeout;

        _httpClient.DefaultRequestHeaders.TryAddWithoutValidation("Cache-Control", "no-store");
        _http = new AgentHttp(_httpClient);
    }

    public static AgentClient Create(string baseUrl) =>
        new(new AgentClientOptions { BaseUrl = new Uri(baseUrl, UriKind.Absolute) });

    public Task<HealthDto> HealthAsync(CancellationToken cancellationToken = default) =>
        _http.HealthAsync(cancellationToken);

    public Task<VersionDto> VersionAsync(CancellationToken cancellationToken = default) =>
        _http.VersionAsync(cancellationToken);

    public Task<AppUpdateCheckDto> GetUpdateAsync(CancellationToken cancellationToken = default) =>
        _http.UpdateAsync(cancellationToken);

    public Task<AppUpdateCheckDto> CheckUpdateAsync(CancellationToken cancellationToken = default) =>
        _http.CheckUpdateAsync(cancellationToken);

    public Task<AppUpdateApplyDto> ApplyUpdateAsync(CancellationToken cancellationToken = default) =>
        _http.ApplyUpdateAsync(cancellationToken);

    public async Task<IReadOnlyList<DeviceDto>> GetDevicesAsync(CancellationToken cancellationToken = default) =>
        await _http.DevicesAsync(cancellationToken).ConfigureAwait(false);

    public async Task<IReadOnlyList<DeviceDto>> DiscoverAsync(CancellationToken cancellationToken = default) =>
        await _http.DiscoverAsync(cancellationToken).ConfigureAwait(false);

    public Task<CapabilitiesDto> GetCapabilitiesAsync(string deviceId, CancellationToken cancellationToken = default) =>
        _http.CapabilitiesAsync(deviceId, cancellationToken);

    public Task<DeviceDto> GetDeviceStatusAsync(string deviceId, CancellationToken cancellationToken = default) =>
        _http.DeviceStatusAsync(deviceId, cancellationToken);

    public async Task<IReadOnlyList<JobDto>> ListJobsAsync(JobKind kind, CancellationToken cancellationToken = default) =>
        await _http.JobsAsync(kind, cancellationToken).ConfigureAwait(false);

    public Task<JobDto> GetJobAsync(JobKind kind, string jobId, CancellationToken cancellationToken = default) =>
        _http.JobAsync(kind, jobId, cancellationToken);

    public async Task<IReadOnlyList<ScanPageDto>> GetPagesAsync(string jobId, CancellationToken cancellationToken = default) =>
        await _http.PagesAsync(jobId, cancellationToken).ConfigureAwait(false);

    public Task<byte[]> GetPageAsync(string jobId, string pageId, CancellationToken cancellationToken = default) =>
        _http.PageBytesAsync(jobId, pageId, cancellationToken);

    public Task<JobDto> ScanAsync(ScanOptions options, string? idempotencyKey = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(options);
        var key = _idempotency.Resolve("scan", idempotencyKey);
        return _http.ScanJobAsync(options, key, cancellationToken);
    }

    public async Task<JobDto> PrintAsync(
        Stream pdf,
        PrintOptions options,
        string? idempotencyKey = null,
        string fileName = "document.pdf",
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(pdf);
        ArgumentNullException.ThrowIfNull(options);
        var key = _idempotency.Resolve("print", idempotencyKey);
        return await _http.PrintJobAsync(pdf, fileName, options, key, cancellationToken).ConfigureAwait(false);
    }

    public Task<JobDto> PrintAsync(
        ReadOnlyMemory<byte> pdf,
        PrintOptions options,
        string? idempotencyKey = null,
        string fileName = "document.pdf",
        CancellationToken cancellationToken = default)
    {
        var stream = new MemoryStream(pdf.ToArray(), writable: false);
        return PrintAsync(stream, options, idempotencyKey, fileName, cancellationToken);
    }

    public Task<JobDto> CancelAsync(JobKind kind, string jobId, CancellationToken cancellationToken = default) =>
        _http.CancelAsync(kind, jobId, cancellationToken);

    public Task DeleteJobAsync(JobKind kind, string jobId, CancellationToken cancellationToken = default) =>
        _http.DeleteJobAsync(kind, jobId, cancellationToken);

    public Task<JobDto> ResumePrintAsync(string jobId, CancellationToken cancellationToken = default) =>
        _http.ResumePrintAsync(jobId, cancellationToken);

    public Task<PrintTrackingDto> GetPrintTrackingAsync(string jobId, CancellationToken cancellationToken = default) =>
        _http.PrintTrackingAsync(jobId, cancellationToken);

    public Task<PresetSnapshotDto> PresetsAsync(string kind, string action, string? revision, object? config, CancellationToken token) =>
        _http.PresetsAsync(kind, action, revision, config, token);

    public Task<CalibrationDto> CalibrationAsync(string action, PrintOptions options, CancellationToken token) =>
        _http.CalibrationAsync(action, options, token);

    public IDisposable Watch(Action<JobEvent> onEvent, Action<WatchState> onState)
    {
        ArgumentNullException.ThrowIfNull(onEvent);
        ArgumentNullException.ThrowIfNull(onState);
        return new EventWatcher(_options, Loopback.EventsUrl(_origin), onEvent, onState);
    }

    public void Dispose() => _httpClient.Dispose();

    public ValueTask DisposeAsync()
    {
        Dispose();
        return ValueTask.CompletedTask;
    }
}
