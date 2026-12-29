namespace OpenTwainPrint.Core;

internal sealed class MockDeviceState(bool? FeederHasPaper = null, DeviceTrayTelemetry[]? Trays = null,
    DeviceSupplyTelemetry[]? Supplies = null, int? QueueDepth = null, bool? AcceptingJobs = null)
{
    private volatile Observation _observation = new("online");

    internal void Start() => _observation = new("busy");

    internal void Finish()
    {
        if (_observation.Status is "busy" or "paused") _observation = new("online");
    }

    internal void Fault(string code)
    {
        if (ToReason(code) is { } reason)
            _observation = new(code == JobErrorCodes.DeviceOffline ? "offline" : "error", reason,
                DateTimeOffset.UtcNow.AddSeconds(10));
    }

    internal DeviceLiveSnapshot Read(DeviceAdapter device)
    {
        var observation = _observation;
        if (observation.Expires <= DateTimeOffset.UtcNow) observation = new("online");
        var trayData = Trays ?? [];
        if (observation.Status == "paused" && observation.TrayId is { } trayId && observation.Reason == "media-empty")
            trayData = trayData.Select(t => t.Id == trayId ? t with { HasPaper = false, Level = 0 } : t).ToArray();
        return new(observation.Status, new(DateTimeOffset.UtcNow, DeviceTelemetrySources.Mock, true,
            observation.Reason is { } reason ? [reason] : [], trayData, Supplies ?? [], QueueDepth,
            observation.Reason == "media-jam" ? null : FeederHasPaper,
            observation.Status == "offline" && device.Printer is not null ? false : AcceptingJobs));
    }

    internal void Pause(string code, string? trayId) => _observation = new("paused", ToReason(code), TrayId: trayId);

    private static string? ToReason(string code) => code switch
    {
        JobErrorCodes.DevicePaperJam => "media-jam",
        JobErrorCodes.DeviceOutOfPaper => "media-empty",
        JobErrorCodes.DeviceOffline => "offline",
        _ => null,
    };

    private sealed record Observation(string Status, string? Reason = null, DateTimeOffset? Expires = null, string? TrayId = null);
}
