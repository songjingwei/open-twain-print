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

    public static string Protocol(string? value) => value?.ToLowerInvariant() switch
    {
        "grayscale" => "灰度",
        "color" => "彩色",
        "blackwhite" => "黑白",
        "feeder" => "自动进纸",
        "flatbed" => "平板",
        "duplex" => "双面进纸",
        "twain" => "TWAIN",
        "wia" => "WIA",
        "escl" => "eSCL",
        "ipp" => "IPP",
        "bypasstray" => "手送纸盒",
        "online" => "在线",
        "idle" => "空闲",
        "loaded" => "就绪",
        "processing" => "处理中",
        "stopped" => "已停止",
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

    public static string Tray(string? value)
    {
        if (string.IsNullOrEmpty(value))
            return "";
        if (value.StartsWith("ipp:tray-", StringComparison.Ordinal)) return $"纸盒 {value[9..]}";
        if (value.ToLowerInvariant().Replace(" ", "").Replace("-", "").Replace("_", "") is
            "auto" or "autoselect" or "automaticallyselect" or "automatic" or "automaticselection" or "自动选择" or "自动选纸" or "自动选择纸盒" or "自動選擇") return "自动";
        if (value.Equals("default", StringComparison.OrdinalIgnoreCase)) return "自动（跟随驱动）";
        if (value.ToLowerInvariant() is "manual paper feed" or "manual" or "manualfeed" or "stack bypass" or "stack-bypass") return "手动送纸";
        if (value == "BypassTray") return "手送纸盒";
        var number = System.Text.RegularExpressions.Regex.Match(value, @"^(?:tray|drawer)[ -]?(\d+)$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        if (number.Success) return $"纸盒 {number.Groups[1].Value}";
        return Protocol(value) == value ? value : Protocol(value);
    }

    public static string Scaling(string? value) => value switch
    {
        "none" => "不缩放",
        "fit" => "适合纸张",
        _ => value ?? "",
    };

    public static string PaperSize(string? name, double widthMm, double heightMm)
    {
        if (!string.IsNullOrWhiteSpace(name))
            return name.Trim();
        return widthMm > 0 && heightMm > 0 ? $"{widthMm:0.##}×{heightMm:0.##} mm" : "";
    }

    public static bool IsActive(string? status) =>
        status is JobStatuses.Accepted or JobStatuses.Running or JobStatuses.Paused;

    public static bool IsTerminal(string? status) =>
        status is JobStatuses.Completed or JobStatuses.Cancelled or JobStatuses.Failed;

    public static bool CanSubmitScan(DeviceDto? device) =>
        IsAvailable(device) && device!.CanScan != false;

    public static bool CanSubmitPrint(DeviceDto? device) =>
        IsAvailable(device) && device!.CanPrint != false;

    private static bool IsAvailable(DeviceDto? device) => device is not null && device.DiscoveryOnly != true &&
        device.Status is not ("offline" or "error" or "paused" or "busy");

    public static string DeviceHint(DeviceDto? device, IReadOnlyList<DeviceDto> all, string mode)
    {
        var reals = all.Where(d => !d.Mock && d.DiscoveryOnly != true).ToList();
        var noun = mode == "print" ? "打印机" : "扫描仪";
        if (device is null)
        {
            if (all.Count == 0)
                return $"没有可用的{noun}，请刷新";
            if (reals.Count > 0)
                return $"请手动选择{noun}。发现真机时不会自动选中。";
            return $"请手动选择{noun}";
        }

        if (device.DiscoveryOnly == true)
            return "仅供查看 · 无法提交作业";
        if (device.Mock)
            return mode == "print" ? "模拟打印，不会出纸" : "模拟扫描，不会操作真实设备";

        return mode == "print"
            ? "真机打印会出纸。请核对设备、纸张与 PDF，确认后再提交。"
            : "真机扫描会操作硬件。请确认已放纸后再开始。";
    }

    public const string PickPdfStep = "选择 PDF 或图片后预览";

    public static string NextStep(
        string tab,
        DeviceDto? device,
        bool hasPdf,
        bool capabilitiesReady,
        string? scanBlock,
        string? printBlock)
    {
        if (tab == "jobs")
            return "可取消进行中的任务，或删除已结束的记录；打开扫描任务可预览并保存";
        if (tab == "print")
        {
            if (!hasPdf)
                return PickPdfStep;
            if (device is null)
                return "请选择打印机";
            if (!capabilitiesReady)
                return printBlock ?? "设备能力加载中，请稍候";
            if (printBlock is not null)
                return printBlock;
            return "核对份数与纸盒后打印";
        }

        if (device is null)
            return "请选择扫描仪，放好纸后再扫描";
        if (!capabilitiesReady)
            return scanBlock ?? "设备能力加载中，请稍候";
        if (scanBlock is not null)
            return scanBlock;
        return "放好纸后点扫描，完成后保存图片";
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
