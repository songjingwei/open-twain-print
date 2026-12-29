using OpenTwainPrint.Client;

namespace OpenTwainPrint.Desktop.Services;

public sealed record ScanChoiceSet(
    IReadOnlyList<int> Dpi,
    IReadOnlyList<string> ColorModes,
    IReadOnlyList<string> PaperSources,
    string PaperSource,
    IReadOnlyList<NamedPaperSize> PageSizes);

public sealed record NamedPaperSize(string Name, string Label, double WidthMm, double HeightMm);

public sealed record PrintMediaChoice(string Key, string Label, double WidthMm, double HeightMm);

public static class DeviceChoices
{
    public static ScanChoiceSet ForScan(CapabilitiesDto caps, bool mockDevice, string? selectedSource)
    {
        var hasSourceCaps = caps.ScanSources is { Length: > 0 };
        var reported = hasSourceCaps
            ? caps.ScanSources!.Select(s => s.PaperSource)
            : caps.PaperSources;
        var sources = reported.Where(v => v is "feeder" or "flatbed" or "duplex").Distinct().ToArray();

        var paperSource = PickFrom(selectedSource, sources, "feeder");
        var source = hasSourceCaps
            ? caps.ScanSources!.FirstOrDefault(s => s.PaperSource == paperSource)
            : null;
        var dpi = (source?.Dpi ?? caps.Dpi).Where(v => v > 0).Distinct().ToArray();
        var colors = (source?.ColorModes ?? caps.ColorModes)
            .Where(v => v is "grayscale" or "color" || (!mockDevice && v == "blackWhite"))
            .Distinct()
            .ToArray();
        var pageSizes = NamedScanSizes(caps, source);
        return new ScanChoiceSet(dpi, colors, sources, paperSource, pageSizes);
    }

    public static IReadOnlyList<NamedPaperSize> NamedScanSizes(CapabilitiesDto caps, ScanSourceCapabilities? source)
    {
        var paper = source?.PaperSizes ?? caps.ScanPaperSizes;
        var catalog = paper?.Sizes ?? [];
        IEnumerable<string> names;
        if (source?.PaperSizes is { } sourcePaper)
            names = sourcePaper.Sizes.Select(s => s.Name);
        else if (source?.PageSizes is { } sourceNames)
            names = sourceNames;
        else if (catalog.Length > 0)
            names = catalog.Select(s => s.Name);
        else
            names = caps.PageSizes;

        var list = new List<NamedPaperSize>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var name in names)
        {
            if (string.IsNullOrWhiteSpace(name) || !seen.Add(name))
                continue;
            var info = catalog.FirstOrDefault(s => string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase))
                ?? caps.ScanPaperSizes?.Sizes.FirstOrDefault(s => string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase));
            list.Add(info is null
                ? new NamedPaperSize(name, UiText.PaperSize(name, 0, 0), 0, 0)
                : new NamedPaperSize(info.Name, UiText.PaperSize(info.Name, info.WidthMm, info.HeightMm), info.WidthMm, info.HeightMm));
        }

        var ranges = source?.PaperSizes?.CustomRanges ??
            (caps.ScanSources is { Length: > 1 } ? [] : caps.ScanPaperSizes?.CustomRanges ?? []);
        for (var i = 0; i < ranges.Length; i++)
            list.Add(new($"custom:{i}", ranges.Length == 1 ? "自定义尺寸" : $"自定义范围 {i + 1}", 0, 0));
        return list;
    }

    public static NamedPaperSize? PickScanSize(string? selectedName, IReadOnlyList<NamedPaperSize> sizes)
    {
        if (sizes.Count == 0)
            return null;
        if (selectedName is not null)
        {
            var keep = sizes.FirstOrDefault(s => string.Equals(s.Name, selectedName, StringComparison.OrdinalIgnoreCase));
            if (keep is not null)
                return keep;
        }

        return sizes.FirstOrDefault(s => string.Equals(s.Name, "A4", StringComparison.OrdinalIgnoreCase)) ?? sizes[0];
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
            return "当前进纸方式未报告受支持的页尺寸";
        return null;
    }

    public static bool SupportsJpeg(IEnumerable<string> formats) =>
        formats.Any(f => string.Equals(f, "jpeg", StringComparison.OrdinalIgnoreCase));

    public static string PickPaperTray(string[]? trays)
    {
        if (trays is not { Length: > 0 })
            return "default";
        var driverDefault = trays.FirstOrDefault(t => string.Equals(t, "default", StringComparison.OrdinalIgnoreCase));
        return driverDefault ?? trays[0];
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

    public static IReadOnlyList<PrintMediaChoice> PrintSizes(CapabilitiesDto caps)
    {
        var media = caps.PrintOptions?.MediaSizes ?? [];
        var named = caps.PrintPaperSizes?.Sizes ?? [];
        var list = new List<PrintMediaChoice>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        if (media.Length > 0)
        {
            foreach (var m in media)
            {
                var match = named.FirstOrDefault(s => SameMm(s.WidthMm, m.WidthMm) && SameMm(s.HeightMm, m.HeightMm));
                var choice = new PrintMediaChoice(
                    MediaKey(m.WidthMm, m.HeightMm),
                    UiText.PaperSize(match?.Name, m.WidthMm, m.HeightMm),
                    m.WidthMm,
                    m.HeightMm);
                if (seen.Add(choice.Key))
                    list.Add(choice);
            }
        }

        var ranges = caps.PrintPaperSizes?.CustomRanges ?? [];
        for (var i = 0; i < ranges.Length; i++)
            list.Add(new($"custom:{i}", ranges.Length == 1 ? "自定义尺寸" : $"自定义范围 {i + 1}", 0, 0));
        return list;
    }

    public static PrintMediaChoice? PickPrintSize(string? selectedKey, IReadOnlyList<PrintMediaChoice> sizes)
    {
        if (sizes.Count == 0)
            return null;
        if (selectedKey is not null)
        {
            var keep = sizes.FirstOrDefault(s => s.Key == selectedKey);
            if (keep is not null)
                return keep;
        }

        return sizes.FirstOrDefault(s => s.Label.StartsWith("A4", StringComparison.OrdinalIgnoreCase)
            || string.Equals(s.Key, MediaKey(210, 297), StringComparison.Ordinal)) ?? sizes[0];
    }

    public static IReadOnlyList<string> ScalingModes(CapabilitiesDto caps) =>
        (caps.PrintOptions?.ScalingModes ?? [])
            .Where(v => v is "none" or "fit")
            .Distinct(StringComparer.Ordinal)
            .ToArray();

    public static string? PickScaling(string? selected, IReadOnlyList<string> modes)
    {
        if (modes.Count == 0)
            return null;
        if (selected is not null && modes.Contains(selected))
            return selected;
        if (modes.Contains("none"))
            return "none";
        return modes[0];
    }

    public static string MediaKey(double widthMm, double heightMm) =>
        string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{widthMm:G17}x{heightMm:G17}");

    public static bool TryParseMediaKey(string? key, out double widthMm, out double heightMm)
    {
        widthMm = heightMm = 0;
        if (string.IsNullOrEmpty(key))
            return false;
        var parts = key.Split('x');
        if (parts.Length != 2)
            return false;
        return double.TryParse(parts[0], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out widthMm)
            && double.TryParse(parts[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out heightMm);
    }

    private static bool SameMm(double a, double b) => Math.Abs(a - b) < 0.05;

    public static PrintChoiceSet ForPrint(
        CapabilitiesDto caps,
        int copies,
        bool duplex,
        bool color,
        string? tray,
        string? mediaKey,
        string? scaling)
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
        var sizes = PrintSizes(caps);
        var size = PickPrintSize(mediaKey, sizes);
        var modes = ScalingModes(caps);
        var scale = PickScaling(scaling, modes);
        return new PrintChoiceSet(min, max, canToggleDuplex, canToggleColor, duplex, color, paperTray, trays, sizes, size, modes, scale);
    }

    public static string? PrintBlockedReason(CapabilitiesDto? caps, DeviceDto? device)
    {
        if (device is not null && (device.DiscoveryOnly == true || device.CanPrint == false))
            return "该设备不能提交打印";
        if (caps is null)
            return "设备能力尚未加载完成";
        if (caps.PrintOptions is null && (caps.PaperTrays is null || caps.PaperTrays.Length == 0))
            return UiText.CanSubmitPrint(device) ? "当前设备未报告打印能力" : null;
        var print = ForPrint(caps, 1, false, true, null, null, null);
        if (print.Trays.Count == 0)
            return "设备未报告纸盒";
        if (print.Sizes.Count == 0)
            return "设备未报告打印纸型";
        if (print.ScalingModes.Count == 0)
            return "设备未报告缩放方式";
        return null;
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
    IReadOnlyList<string> Trays,
    IReadOnlyList<PrintMediaChoice> Sizes,
    PrintMediaChoice? Size,
    IReadOnlyList<string> ScalingModes,
    string? Scaling);
