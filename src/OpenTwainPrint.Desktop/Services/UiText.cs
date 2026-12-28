using OpenTwainPrint.Client;

namespace OpenTwainPrint.Desktop.Services;

public static class UiText
{
    public static string JobStatus(string? status) => status switch
    {
        JobStatuses.Accepted => "已受理",
        JobStatuses.Running => "执行中",
        JobStatuses.Paused => "已暂停",
        JobStatuses.Completed => "已完成",
        JobStatuses.Cancelled => "已取消",
        JobStatuses.Failed => "失败",
        JobStatuses.Unknown => "未知（请勿据此自动重印）",
        _ => status ?? "",
    };

    public static string WatchState(WatchState state) => state switch
    {
        Client.WatchState.Connected => "已连接",
        Client.WatchState.Connecting => "连接中",
        Client.WatchState.Degraded => "降级（自动重连中，可用刷新核对任务）",
        Client.WatchState.Disconnected => "已断开，请检查本机服务后点重连",
        _ => state.ToString(),
    };

    public static string Protocol(string? value) => value switch
    {
        "grayscale" => "灰度",
        "color" => "彩色",
        "blackWhite" => "黑白",
        "feeder" => "自动进纸器（ADF）",
        "flatbed" => "平板",
        "duplex" => "双面进纸",
        "twain" => "TWAIN",
        "wia" => "WIA",
        "escl" => "eSCL",
        "byPassTray" => "手送纸盒",
        "online" => "在线",
        "offline" => "离线",
        "busy" => "忙碌",
        "paused" => "已暂停",
        "error" => "异常",
        "unknown" => "未知",
        "jpeg" => "JPEG",
        "mock" => "模拟",
        "hybrid" => "本机服务可用",
        _ => value ?? "",
    };

    public static string Dpi(int dpi) => $"{dpi} DPI";

    public static string Tray(string? value) =>
        string.IsNullOrEmpty(value) ? "" : (Protocol(value) == value ? value : Protocol(value));

    public static bool IsActive(string? status) =>
        status is JobStatuses.Accepted or JobStatuses.Running or JobStatuses.Paused;

    public static bool CanSubmitScan(DeviceDto? device) =>
        device is not null && device.DiscoveryOnly != true && device.CanScan != false;

    public static bool CanSubmitPrint(DeviceDto? device) =>
        device is not null && device.DiscoveryOnly != true && device.CanPrint != false;

    public static string DeviceHint(DeviceDto? device, IReadOnlyList<DeviceDto> all, string mode)
    {
        var reals = all.Where(d => !d.Mock && d.DiscoveryOnly != true).ToList();
        if (device is null)
        {
            if (reals.Count > 0)
                return "请手动选择要使用的设备。发现真实设备时不会自动选中或提交。";
            return all.Count > 0 ? "请手动选择要使用的设备" : "请刷新以发现可用设备";
        }

        if (device.DiscoveryOnly == true)
            return "仅供查看 · 无法提交作业";
        if (device.Mock)
        {
            return reals.Count > 0
                ? "当前为模拟设备，不会实际扫描或打印。请手选真机，不会自动改用或提交。"
                : "当前为模拟设备，不会实际扫描或打印。";
        }

        return mode == "print"
            ? "真实打印会出纸。提交前请核对设备、纸张与 PDF，并在对话框中确认。"
            : "扫描会操作所选的真实设备。请确认纸张就位后再开始。";
    }

    public static string DeviceGroup(DeviceDto device)
    {
        if (device.DiscoveryOnly == true)
            return "发现的队列（仅查看）";
        if (device.Mock)
            return "模拟设备";
        return "设备";
    }
}
