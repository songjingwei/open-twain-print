namespace OpenTwainPrint.Client;

/// <summary>
/// Desktop and other loopback clients talk to the Agent only through HTTP and WebSocket.
/// </summary>
public interface IAgentClient : IAsyncDisposable
{
    Task<HealthDto> HealthAsync(CancellationToken cancellationToken = default);
    Task<VersionDto> VersionAsync(CancellationToken cancellationToken = default);
    Task<AppUpdateCheckDto> GetUpdateAsync(CancellationToken cancellationToken = default);
    Task<AppUpdateCheckDto> CheckUpdateAsync(CancellationToken cancellationToken = default);
    Task<AppUpdateApplyDto> ApplyUpdateAsync(CancellationToken cancellationToken = default);
    Task<IReadOnlyList<DeviceDto>> GetDevicesAsync(CancellationToken cancellationToken = default);
    Task<IReadOnlyList<DeviceDto>> DiscoverAsync(CancellationToken cancellationToken = default);
    Task<CapabilitiesDto> GetCapabilitiesAsync(string deviceId, CancellationToken cancellationToken = default);
    Task<DeviceDto> GetDeviceStatusAsync(string deviceId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<JobDto>> ListJobsAsync(JobKind kind, CancellationToken cancellationToken = default);
    Task<JobDto> GetJobAsync(JobKind kind, string jobId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<ScanPageDto>> GetPagesAsync(string jobId, CancellationToken cancellationToken = default);
    Task<byte[]> GetPageAsync(string jobId, string pageId, CancellationToken cancellationToken = default);
    Task<JobDto> ScanAsync(ScanOptions options, string? idempotencyKey = null, CancellationToken cancellationToken = default);
    Task<JobDto> PrintAsync(Stream pdf, PrintOptions options, string? idempotencyKey = null, string fileName = "document.pdf", CancellationToken cancellationToken = default);
    Task<JobDto> PrintAsync(ReadOnlyMemory<byte> pdf, PrintOptions options, string? idempotencyKey = null, string fileName = "document.pdf", CancellationToken cancellationToken = default);
    Task<JobDto> CancelAsync(JobKind kind, string jobId, CancellationToken cancellationToken = default);
    Task DeleteJobAsync(JobKind kind, string jobId, CancellationToken cancellationToken = default);
    Task<JobDto> ResumePrintAsync(string jobId, CancellationToken cancellationToken = default);
    Task<PrintTrackingDto> GetPrintTrackingAsync(string jobId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Subscribe to <c>/api/v1/events</c>. Dispose the handle to stop heartbeats and reconnects.
    /// Callbacks may run on thread-pool threads; marshal to the UI thread in Desktop.
    /// </summary>
    IDisposable Watch(Action<JobEvent> onEvent, Action<WatchState> onState);
}
