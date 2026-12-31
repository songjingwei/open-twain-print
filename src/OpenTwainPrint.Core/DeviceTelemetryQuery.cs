namespace OpenTwainPrint.Core;

public sealed class DeviceTelemetryQuery
{
    private static readonly TimeSpan CacheTtl = TimeSpan.FromSeconds(2);
    private readonly TimeSpan _timeout;
    private readonly Func<DeviceAdapter, CancellationToken, Task<DeviceLiveSnapshot?>> _read;
    private readonly object _gate = new();
    private readonly Dictionary<DeviceAdapter, Task<DeviceLiveSnapshot>> _pending = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<string, CacheEntry> _cache = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Task<DeviceLiveSnapshot?>> _native = new(StringComparer.Ordinal);

    public DeviceTelemetryQuery()
    {
        _timeout = TimeSpan.FromMilliseconds(2200);
        _read = ReadAsync;
    }

    internal DeviceTelemetryQuery(Func<DeviceAdapter, CancellationToken, Task<DeviceLiveSnapshot?>> read, TimeSpan timeout)
    {
        _read = read;
        _timeout = timeout;
    }

    public async Task<DeviceLiveSnapshot> QueryAsync(DeviceAdapter device, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        if (device.Mock && device.MockState is { } mock) return mock.Read(device);
        Task<DeviceLiveSnapshot> pending;
        lock (_gate)
        {
            if (_cache.TryGetValue(device.DeviceId, out var cached) && ReferenceEquals(cached.Device, device) &&
                cached.Expires > DateTimeOffset.UtcNow)
                return cached.Snapshot;
            if (!_pending.TryGetValue(device, out pending!))
            {
                if (_pending.Count >= 4) return CatalogSnapshot(device);
                pending = Task.Run(() => RefreshAsync(device));
                _pending.Add(device, pending);
            }
        }

        try { return await pending.WaitAsync(_timeout, token).ConfigureAwait(false); }
        catch (TimeoutException) { return CatalogSnapshot(device); }
    }

    private async Task<DeviceLiveSnapshot> RefreshAsync(DeviceAdapter device)
    {
        using var timeout = new CancellationTokenSource(_timeout);
        DeviceLiveSnapshot snapshot;
        try
        {
            snapshot = await _read(device, timeout.Token).ConfigureAwait(false) ?? CatalogSnapshot(device);
        }
        catch (Exception)
        {
            snapshot = CatalogSnapshot(device);
        }
        lock (_gate)
        {
            _pending.Remove(device);
            if (_cache.Count >= 64) _cache.Remove(_cache.MinBy(pair => pair.Value.Expires).Key);
            _cache[device.DeviceId] = new(device, DateTimeOffset.UtcNow + CacheTtl, snapshot);
        }
        return snapshot;
    }

    private async Task<DeviceLiveSnapshot?> ReadAsync(DeviceAdapter device, CancellationToken token)
    {
        if (device.ScannerStatusEndpoint is { } endpoint)
            return await EsclScannerTelemetry.ReadAsync(endpoint, token).ConfigureAwait(false);
        if (!device.IsPrintQueue) return null;

        if (device.DeviceId.StartsWith("network-print-", StringComparison.Ordinal))
            return await QueueIppEndpoint.QueryTelemetryAsync(device.QueuePort, device.Capabilities.PaperTrays, token);
        var queueTask = ReadQueueAsync(device, token);
        var trays = OperatingSystem.IsWindows() && device.Printer is WindowsPdfPrinter printer
            ? printer.CurrentCapabilities.PaperTrays : device.Capabilities.PaperTrays;
        var ipp = await QueueIppEndpoint.QueryTelemetryAsync(device.QueuePort, trays, token).ConfigureAwait(false);
        var queue = await queueTask.ConfigureAwait(false);
        return Combine(queue, ipp);
    }

    private async Task<DeviceLiveSnapshot?> ReadQueueAsync(DeviceAdapter device, CancellationToken token)
    {
        if (!OperatingSystem.IsWindows() && !OperatingSystem.IsMacOS()) return null;
        Task<DeviceLiveSnapshot?> operation;
        lock (_gate)
        {
            if (!_native.TryGetValue(device.DeviceId, out operation!))
            {
                // Native spooler calls cannot be cancelled. Hold the slot until the call actually returns.
                if (_native.Count >= 4) return null;
                operation = Task.Factory.StartNew(() =>
                {
                    try
                    {
                        return OperatingSystem.IsWindows() ? WindowsPrintQueueProvider.ReadLive(device)
                            : MacPrintQueueProvider.ReadLive(device.Name);
                    }
                    catch (Exception) { return null; }
                    finally { lock (_gate) _native.Remove(device.DeviceId); }
                }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
                _native.Add(device.DeviceId, operation);
            }
        }
        try { return await operation.WaitAsync(TimeSpan.FromMilliseconds(900), token).ConfigureAwait(false); }
        catch (TimeoutException) { return null; }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { return null; }
    }

    internal static DeviceLiveSnapshot? Combine(DeviceLiveSnapshot? queue, DeviceLiveSnapshot? ipp)
    {
        if (queue is null || ipp is null) return ipp ?? queue;
        var status = queue.Status is "offline" or "paused" or "error" ? queue.Status
            : ipp.Status is "unknown" || queue.Status == "busy" && ipp.Status == "online" ? queue.Status : ipp.Status;
        return new(status, ipp.Telemetry with
        {
            Source = $"{queue.Telemetry.Source}+ipp",
            Reasons = queue.Telemetry.Reasons.Concat(ipp.Telemetry.Reasons).Distinct(StringComparer.Ordinal).ToArray(),
            QueueDepth = ipp.Telemetry.QueueDepth ?? queue.Telemetry.QueueDepth,
            LocalQueueDepth = queue.Telemetry.QueueDepth,
        });
    }

    private static DeviceLiveSnapshot CatalogSnapshot(DeviceAdapter device) =>
        new(device.Status, new DeviceTelemetry(DateTimeOffset.UtcNow, DeviceTelemetrySources.Catalog, Live: false,
            [], [], []));

    private sealed record CacheEntry(DeviceAdapter Device, DateTimeOffset Expires, DeviceLiveSnapshot Snapshot);
}
