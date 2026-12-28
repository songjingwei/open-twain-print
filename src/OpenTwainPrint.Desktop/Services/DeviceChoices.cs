using OpenTwainPrint.Client;

namespace OpenTwainPrint.Desktop.Services;

public sealed record ScanChoiceSet(
    IReadOnlyList<int> Dpi,
    IReadOnlyList<string> ColorModes,
    IReadOnlyList<string> PaperSources,
    string PaperSource,
    IReadOnlyList<string> PageSizes);

public static class DeviceChoices
{
    public static ScanChoiceSet ForScan(CapabilitiesDto caps, bool mockDevice, string? selectedSource)
    {
        var hasSourceCaps = !mockDevice && caps.ScanSources is { Length: > 0 };
        var reported = hasSourceCaps
            ? caps.ScanSources!.Select(s => s.PaperSource)
            : caps.PaperSources;
        var sources = mockDevice
            ? new[] { PickPaperSource(caps.PaperSources) }
            : reported.Where(v => v is "feeder" or "flatbed" or "duplex").Distinct().ToArray();
        if (sources.Length == 0 && caps.PaperSources.Length > 0)
            sources = [PickPaperSource(caps.PaperSources)];

        var paperSource = PickFrom(selectedSource, sources, "flatbed");
        var source = hasSourceCaps
            ? caps.ScanSources!.FirstOrDefault(s => s.PaperSource == paperSource)
            : null;
        var dpi = (source?.Dpi ?? caps.Dpi).Where(v => v > 0).Distinct().ToArray();
        var colors = (source?.ColorModes ?? caps.ColorModes)
            .Where(v => v is "grayscale" or "color" || (!mockDevice && v == "blackWhite"))
            .Distinct()
            .ToArray();
        var pageSizes = mockDevice
            ? new[] { PickPageSize(caps.PageSizes) }
            : caps.PageSizes.Any(s => string.Equals(s, "A4", StringComparison.OrdinalIgnoreCase)) ? ["A4"] : Array.Empty<string>();
        return new ScanChoiceSet(dpi, colors, sources, paperSource, pageSizes);
    }

    public static string? ScanBlockedReason(CapabilitiesDto? caps, bool mockDevice, string? selectedSource)
    {
        if (caps is null)
            return "设备能力尚未加载完成";
        if (!SupportsJpeg(caps.Formats))
            return "当前设备不支持 JPEG 扫描";
        var choices = ForScan(caps, mockDevice, selectedSource);
        if (choices.PaperSources.Count == 0)
            return "设备未报告受支持的进纸方式";
        if (choices.Dpi.Count == 0)
            return "当前进纸方式未报告受支持的分辨率";
        if (choices.ColorModes.Count == 0)
            return "当前进纸方式未报告受支持的色彩模式";
        if (choices.PageSizes.Count == 0)
            return "设备未报告支持 A4 页尺寸";
        return null;
    }

    public static bool SupportsJpeg(IEnumerable<string> formats) =>
        formats.Any(f => string.Equals(f, "jpeg", StringComparison.OrdinalIgnoreCase));

    public static string PickPaperTray(string[]? trays)
    {
        if (trays is not { Length: > 0 })
            return "byPassTray";
        return trays.Contains("byPassTray") ? "byPassTray" : trays[0];
    }

    public static string PickPaperSource(string[] sources)
    {
        if (sources.Length == 0)
            return "feeder";
        return sources.Contains("feeder") ? "feeder" : sources[0];
    }

    public static string PickPageSize(string[] pageSizes)
    {
        var a4 = pageSizes.FirstOrDefault(s => string.Equals(s, "A4", StringComparison.OrdinalIgnoreCase));
        return a4 ?? (pageSizes.Length > 0 ? pageSizes[0] : "A4");
    }

    public static int PickDpi(int? selected, IReadOnlyList<int> available, int fallback)
    {
        if (selected is int value && available.Contains(value))
            return value;
        if (available.Contains(fallback))
            return fallback;
        return available.Count > 0 ? available[0] : fallback;
    }

    public static T PickFrom<T>(T? selected, IReadOnlyList<T> available, T fallback)
        where T : class
    {
        if (selected is not null && available.Contains(selected))
            return selected;
        if (available.Contains(fallback))
            return fallback;
        return available.Count > 0 ? available[0] : fallback;
    }

    public static PrintChoiceSet ForPrint(CapabilitiesDto caps, int copies, bool duplex, bool color, string? tray)
    {
        var opt = caps.PrintOptions;
        var min = Math.Max(1, opt?.Copies.Min ?? 1);
        var max = opt?.Copies.Max ?? min;
        if (max < min)
            max = min;
        copies = Math.Clamp(copies <= 0 ? min : copies, min, max);

        var duplexOpts = opt?.Duplex ?? [];
        var colorOpts = opt?.Color ?? [];
        var canToggleDuplex = duplexOpts.Contains(true) && duplexOpts.Contains(false);
        var canToggleColor = colorOpts.Contains(true) && colorOpts.Contains(false);
        if (!duplexOpts.Contains(true))
            duplex = false;
        else if (!duplexOpts.Contains(false))
            duplex = true;
        if (!colorOpts.Contains(true))
            color = false;
        else if (!colorOpts.Contains(false))
            color = true;

        var trays = caps.PaperTrays ?? [];
        var paperTray = PickFrom(tray, trays, PickPaperTray(trays));
        return new PrintChoiceSet(min, max, canToggleDuplex, canToggleColor, duplex, color, paperTray, trays);
    }
}

public sealed record PrintChoiceSet(
    int CopiesMin,
    int CopiesMax,
    bool CanToggleDuplex,
    bool CanToggleColor,
    bool Duplex,
    bool Color,
    string PaperTray,
    IReadOnlyList<string> Trays);
