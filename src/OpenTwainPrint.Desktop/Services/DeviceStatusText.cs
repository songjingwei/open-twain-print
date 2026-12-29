using OpenTwainPrint.Client;

namespace OpenTwainPrint.Desktop.Services;

public static class DeviceStatusText
{
    public static bool NeedsAttention(DeviceDto? device, string? mode = null)
    {
        if (device?.Status is "offline" or "error" or "paused") return true;
        if (device?.Telemetry is not { } tel) return false;
        return tel.AcceptingJobs == false || tel.Reasons.Any(r => IsFaultReason(r) || SplitReason(r).Severity == "warning") ||
            (mode == "print" && tel.Trays?.Any(tray => tray.HasPaper == false) == true) ||
            (mode == "scan" && tel.FeederHasPaper == false);
    }

    public static string Summary(DeviceDto? device, string? mode = null)
    {
        if (device is null)
            return "";
        var tel = device.Telemetry;
        var status = UiText.Protocol(device.Status);
        var parts = new List<string> { tel is { Live: false } ? $"非实时 · {status}" : status };
        if (tel?.AcceptingJobs == false)
            parts.Add("暂不接件");
        if (tel is null)
            return string.Join(" · ", parts);

        parts.AddRange(tel.Reasons.Where(IsBlockingReason).Select(ReasonLabel));
        var trays = tel.Trays ?? [];
        var empty = trays.Count(t => t.HasPaper == false);
        var withPaper = trays.Count(t => t.HasPaper == true);
        var unknown = trays.Count(t => t.HasPaper is null);
        if (empty > 0 && withPaper > 0)
            parts.Add($"{empty} 个纸盒无纸");
        else if (empty > 0 && withPaper == 0 && trays.Length > 0)
            parts.Add(empty == trays.Length ? "纸盒无纸" : $"{empty} 个纸盒无纸");
        else if (empty == 0 && unknown > 0 && withPaper == 0 && trays.Length > 0)
            parts.Add("纸盒余量未知");

        var feeder = FeederLine(device, mode);
        if (feeder is not null)
            parts.Add(feeder);
        if ((tel.QueueDepth ?? tel.LocalQueueDepth) is int depth && depth > 0)
            parts.Add($"排队 {depth}");

        var extra = tel.Reasons.Where(r => !IsBlockingReason(r) && AdfState(r) is null &&
                (empty == 0 || !SplitReason(r).BaseReason.Equals("media-empty", StringComparison.OrdinalIgnoreCase)))
            .Select(ReasonLabel).Distinct().Where(label => !parts.Contains(label)).ToList();
        if (extra.Count == 1)
            parts.Add(extra[0]);
        else if (extra.Count > 1)
            parts.Add($"{extra.Count} 项提示");

        return string.Join(" · ", parts.Distinct());
    }

    public static IReadOnlyList<string> Details(DeviceDto? device, string? mode = null)
    {
        if (device?.Telemetry is not { } tel)
            return [];
        var lines = new List<string>();
        var reasons = tel.Reasons.Where(r => AdfState(r) is null);
        var faults = reasons.Where(IsFaultReason).Select(ReasonLabel).ToList();
        var notices = reasons.Where(r => !IsFaultReason(r)).Select(ReasonLabel).ToList();
        if (faults.Count > 0)
            lines.Add("异常：" + string.Join("、", faults));
        if (notices.Count > 0)
            lines.Add("提示：" + string.Join("、", notices));
        var feeder = FeederLine(device, mode);
        if (feeder is not null)
            lines.Add(feeder);
        foreach (var tray in tel.Trays ?? [])
            lines.Add(TrayLine(tray));
        foreach (var supply in tel.Supplies ?? [])
            lines.Add(SupplyLine(supply));
        if (tel.LocalQueueDepth is int localDepth)
            lines.Add($"本机排队 {localDepth} 项");
        if (tel.QueueDepth is int depth)
        {
            var label = tel.LocalQueueDepth.HasValue ? "设备排队" : tel.Source?.ToLowerInvariant() switch
            {
                "ipp" => "设备排队",
                "windows-spooler" or "cups" => "本机排队",
                _ => "排队",
            };
            lines.Add($"{label} {depth} 项");
        }
        if (tel.AcceptingJobs == false)
            lines.Add("当前不接受新作业");
        else if (tel.AcceptingJobs == true)
            lines.Add("正在接受作业");
        var source = SourceLabel(tel.Source);
        lines.Add(tel.Live ? $"实时 · {source}" : $"缓存 · {source}");
        return lines;
    }

    public static string ReasonLabel(string reason)
    {
        var (baseReason, severity) = SplitReason(reason);
        var mapped = AdfState(reason) ?? (baseReason.ToLowerInvariant() switch
        {
            "media-jam" => "卡纸",
            "media-empty" => "缺纸",
            "media-low" => "纸量偏低",
            "door-open" => "舱门打开",
            "cover-open" => "盖板打开",
            "toner-low" => "碳粉偏低",
            "toner-empty" => "碳粉用尽",
            "marker-supply-low" => "耗材偏低",
            "marker-supply-empty" => "耗材用尽",
            "offline" => "离线",
            "paused" => "已暂停",
            "input-tray-missing" => "纸盒未装入",
            "adf-jam" => "ADF 卡纸",
            "adf-misfed" => "ADF 进纸失败",
            _ => UiText.Protocol(baseReason),
        });
        return severity switch
        {
            "report" => mapped + "（报告）",
            "warning" => mapped + "（警告）",
            "error" => mapped + "（错误）",
            _ => mapped,
        };
    }

    public static bool IsBlockingReason(string reason)
    {
        var (baseReason, severity) = SplitReason(reason);
        if (severity is "report" or "warning")
            return false;
        return baseReason.ToLowerInvariant() is "media-jam" or "door-open" or "cover-open" or "toner-empty" or "offline" or "paused" or "adf-jam" or "adf-misfed";
    }

    public static string? FeederLine(DeviceDto? device, string? mode = null)
    {
        if (device is null || !ShowFeeder(device, mode) || device.Telemetry is not { } tel)
            return null;
        var reported = tel.Reasons.Select(AdfState).ToArray();
        if (reported.Contains("ADF 进纸中"))
            return "ADF 进纸中";
        if (tel.FeederHasPaper == true)
            return "ADF 有纸";
        if (tel.FeederHasPaper == false)
            return "ADF 无纸";
        if (reported.FirstOrDefault(text => text is not null) is { } state)
            return state;
        if (tel.FeederHasPaper is null && mode != "print")
            return "ADF 纸张未知";
        return null;
    }

    public static string? TrayRemain(DeviceTrayTelemetryDto tray)
    {
        var hasLevel = tray.Level is double level && double.IsFinite(level) && level >= 0;
        var hasCapacity = tray.Capacity is double capacity && double.IsFinite(capacity) && capacity > 0;
        if (hasLevel && hasCapacity)
        {
            if (tray.Level > tray.Capacity)
                return null;
            return $"余 {FormatQty(tray.Level!.Value)}/{FormatQty(tray.Capacity!.Value)}";
        }
        return hasLevel ? $"余量 {FormatQty(tray.Level!.Value)}" : null;
    }

    public static string TrayLine(DeviceTrayTelemetryDto tray)
    {
        var title = TrayTitle(tray);
        var remain = TrayRemain(tray);
        var paper = tray.HasPaper switch { true => "有纸", false => "无纸", _ => "未知" };
        return remain is null ? $"{title}：{paper}" : $"{title}：{paper}，{remain}";
    }

    public static string SupplyLine(DeviceSupplyTelemetryDto supply)
    {
        var color = System.Text.RegularExpressions.Regex.Match(supply.Name,
            @"\b(black|cyan|magenta|yellow)\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        var label = color.Value.ToLowerInvariant() switch
        {
            "black" => "黑色",
            "cyan" => "青色",
            "magenta" => "品红色",
            "yellow" => "黄色",
            _ => null,
        };
        var name = label is null ? supply.Name : $"{label}碳粉（{supply.Name}）";
        if (supply.Percent is not double percent || !double.IsFinite(percent) || percent is < 0 or > 100)
            return $"{name}：未知";
        return $"{name}：{Math.Round(percent)}%";
    }

    public static string JobErrorLabel(JobDto job)
    {
        if (job.Kind == JobKinds.Print && job.Status == JobStatuses.Unknown)
        {
            var unknown = TranslateError(job.ErrorCode);
            return string.IsNullOrEmpty(unknown) ? "结果未知，请勿重复提交" : unknown + "。请勿重复提交";
        }
        if (job.ErrorCode == "scan.noPagesKept")
            return "开启空白页过滤后没有收到图像，请检查进纸情况或关闭过滤后再试。";
        var mapped = TranslateError(job.ErrorCode);
        if (job.Kind == JobKinds.Scan && job.Status == JobStatuses.Failed && string.IsNullOrEmpty(mapped))
            return "扫描失败，请检查设备后重试";
        return mapped;
    }

    public static string JobProgressLine(JobDto job)
    {
        if (job.Progress is not { } progress)
            return job.PageCount > 0 ? $"已处理 {job.PageCount} 页" : "";
        var known = progress.Total is int total && total > 0;
        var count = known ? $"{progress.Current}/{progress.Total}" : progress.Current.ToString();
        return progress.Stage switch
        {
            "scanning" => known ? $"已扫描 {count} 面" : $"已扫描 {progress.Current} 面",
            "rendering" => known ? $"已渲染 {count} 页" : $"已渲染 {progress.Current} 页",
            "spooling" => known ? $"已送队列 {count} 页" : $"已送队列 {progress.Current} 页",
            "submitting" => "正在提交（页数未知）",
            "submitted" => "已提交到系统或设备（不等于出纸）",
            _ => known ? $"{progress.Stage} {count}" : $"{progress.Stage} {progress.Current}",
        };
    }

    private static string? AdfState(string reason) => SplitReason(reason).BaseReason.ToLowerInvariant() switch
    {
        "scanner-adf-empty" or "adf-empty" or "scanneradfempty" => "ADF 无纸",
        "adf-loaded" or "scanneradfloaded" => "ADF 有纸",
        "adf-processing" => "ADF 进纸中",
        _ => null,
    };

    private static bool IsFaultReason(string reason)
    {
        var (baseReason, severity) = SplitReason(reason);
        return !baseReason.Equals("loaded", StringComparison.OrdinalIgnoreCase) &&
            (severity == "error" || IsBlockingReason(reason));
    }

    private static string SourceLabel(string? source)
    {
        if (string.IsNullOrWhiteSpace(source))
            return "设备";
        return string.Join(" 与 ", source.Split('+', StringSplitOptions.TrimEntries).Select(part => part.ToLowerInvariant() switch
        {
            "windows-spooler" => "Windows 打印队列",
            "cups" => "CUPS 打印队列",
            "ipp" => "IPP 设备",
            "catalog" => "设备列表",
            _ => UiText.Protocol(part),
        }));
    }

    private static string TranslateError(string? code) => code switch
    {
        null or "" => "",
        "device.paperJam" => "卡纸",
        "device.offline" => "设备离线",
        "device.outOfPaper" => "缺纸",
        "device.busy" => "设备忙",
        "print.invalidPdf" => "请选择可读取的 1–50 页 PDF",
        "print.pageSizeMismatch" => "PDF 页面尺寸或方向与所选纸张不符",
        "print.queueUnavailable" => "请检查 Windows 打印队列和驱动状态",
        "print.outcomeUnknown" => "打印结果未知",
        _ => code,
    };

    private static bool ShowFeeder(DeviceDto device, string? mode)
    {
        if (device.CanScan == false)
            return false;
        if (mode == "print")
            return device.CanScan == true;
        return mode == "scan" || device.CanScan == true;
    }

    private static (string BaseReason, string? Severity) SplitReason(string reason)
    {
        var value = reason.Trim();
        foreach (var tag in new[] { "report", "warning", "error" })
        {
            if (value.EndsWith("-" + tag, StringComparison.OrdinalIgnoreCase))
                return (value[..^(tag.Length + 1)], tag);
        }
        return (value, null);
    }

    private static string TrayTitle(DeviceTrayTelemetryDto tray)
    {
        if (!string.IsNullOrWhiteSpace(tray.Name))
        {
            var labeled = UiText.Tray(tray.Name);
            return labeled;
        }
        return UiText.Tray(tray.Id);
    }

    private static string FormatQty(double value) =>
        Math.Abs(value % 1) < 0.0001 ? ((int)value).ToString() : value.ToString("0.#");
}
