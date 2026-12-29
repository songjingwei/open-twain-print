using System.Globalization;

namespace OpenTwainPrint.Core;

internal static class IppPrinterTelemetry
{
    internal const int Idle = 3, Processing = 4, Stopped = 5;
    internal const int LevelUnknown = -2, LevelSome = -3;

    internal static readonly string[] RequestedAttributes =
    [
        "printer-state", "printer-state-reasons", "printer-is-accepting-jobs", "queued-job-count",
        "printer-input-tray", "media-source-supported", "marker-names", "marker-levels", "printer-supply",
    ];

    internal static DeviceLiveSnapshot? Parse(ReadOnlySpan<byte> response, string[]? trayIds = null)
    {
        if (!IppAttributes.TryRead(response, out var fields)) return null;

        int? state = null;
        bool? accepting = null;
        int? queued = null;
        var reasons = new List<string>();
        var markerNames = new List<string>();
        var markerLevels = new List<int?>();
        var supplyValues = new List<string>();
        var trays = new List<RawTray>();
        var sources = new List<string>();

        foreach (var (name, tag, value) in fields)
        {
            switch (name)
            {
                case "printer-state":
                    state = IppAttributes.Integer(tag, value);
                    break;
                case "printer-is-accepting-jobs":
                    accepting = IppAttributes.Boolean(tag, value);
                    break;
                case "queued-job-count":
                    queued = IppAttributes.Integer(tag, value);
                    break;
                case "printer-state-reasons" when tag is 0x44 or 0x42:
                    reasons.Add(IppAttributes.Text(value));
                    break;
                case "marker-names" when tag is 0x41 or 0x42:
                    markerNames.Add(IppAttributes.Text(value));
                    break;
                case "marker-levels":
                    markerLevels.Add(IppAttributes.Integer(tag, value));
                    break;
                case "printer-supply" when tag is 0x30 or 0x41 or 0x42:
                    supplyValues.Add(IppAttributes.Text(value));
                    break;
                case "printer-input-tray" when tag is 0x30 or 0x41 or 0x42:
                    if (ParseInputTray(IppAttributes.Text(value)) is { } tray) trays.Add(tray);
                    break;
                case "media-source-supported" when tag is 0x44 or 0x42:
                    sources.Add(IppAttributes.Text(value));
                    break;
            }
        }

        var mappedReasons = reasons.Select(PublicReason).Where(reason => reason.Length > 0)
            .Distinct(StringComparer.Ordinal).ToArray();
        var trayData = MapTrays(trays, sources, trayIds);
        var supplies = ParseSupplies(markerNames, markerLevels, supplyValues);
        if (state is not (Idle or Processing or Stopped) && accepting is null && queued is not >= 0 &&
            mappedReasons.Length == 0 && trayData.Length == 0 && supplies.Length == 0) return null;
        var telemetry = new DeviceTelemetry(
            DateTimeOffset.UtcNow,
            DeviceTelemetrySources.Ipp,
            Live: true,
            mappedReasons,
            trayData,
            supplies,
            QueueDepth: queued is >= 0 ? queued : null,
            FeederHasPaper: null,
            AcceptingJobs: accepting);
        return new DeviceLiveSnapshot(MapStatus(state, mappedReasons), telemetry);
    }

    internal static string PublicReason(string raw)
    {
        var normalized = DeviceTelemetryReasons.Normalize(raw);
        if (normalized is "" or "none") return "";
        var suffix = raw.Trim().ToLowerInvariant().Split('-')[^1];
        return suffix is "report" or "warning" or "error" ? $"{normalized}-{suffix}" : normalized;
    }

    internal static string MapStatus(int? printerState, IReadOnlyList<string> reasons)
    {
        var set = reasons.Where(reason => !reason.EndsWith("-report", StringComparison.Ordinal) &&
            !reason.EndsWith("-warning", StringComparison.Ordinal)).Select(DeviceTelemetryReasons.Normalize)
            .ToHashSet(StringComparer.Ordinal);
        if (set.Contains(DeviceTelemetryReasons.Offline)) return "offline";
        if (printerState == Processing) return "busy";
        if (set.Contains(DeviceTelemetryReasons.Paused)) return "paused";
        if (printerState == Stopped) return "error";
        if (printerState == Idle) return "online";
        return "unknown";
    }

    internal static DeviceTrayTelemetry[] MapTrays(IReadOnlyList<RawTray> trays, IReadOnlyList<string> sources,
        string[]? trayIds)
    {
        var mapped = new List<DeviceTrayTelemetry>();
        var used = new HashSet<string>(StringComparer.Ordinal);
        foreach (var tray in trays.Where(t => !IsVirtualAuto(t.Name, t.Type)))
        {
            if (ResolveTrayId(tray, sources, trayIds, used) is not { } id) continue;
            if (used.Add(id)) mapped.Add(ToTelemetry(id, tray));
        }
        return mapped.ToArray();
    }

    internal static DeviceTrayTelemetry ToTelemetry(string id, RawTray tray)
    {
        var (hasPaper, level, capacity) = DecodeLevel(tray.Level, tray.Capacity);
        var name = string.IsNullOrWhiteSpace(tray.Name) ? id : tray.Name.Trim();
        return new DeviceTrayTelemetry(id, name, hasPaper, level, capacity);
    }

    internal static (bool? HasPaper, int? Level, int? Capacity) DecodeLevel(int? rawLevel, int? capacity)
    {
        int? shownCapacity = capacity is > 0 ? capacity : null;
        return rawLevel switch
        {
            LevelUnknown => (null, null, shownCapacity),
            LevelSome => (true, null, shownCapacity),
            0 => (false, 0, shownCapacity),
            > 0 when shownCapacity is { } max && rawLevel > max => (true, null, shownCapacity),
            > 0 => (true, rawLevel, shownCapacity),
            _ => (null, null, shownCapacity),
        };
    }

    internal static DeviceSupplyTelemetry[] ParseSupplies(IReadOnlyList<string> names, IReadOnlyList<int?> levels,
        IReadOnlyList<string> printerSupply)
    {
        if (names.Count > 0 && names.Count == levels.Count)
            return names.Select((name, i) => new DeviceSupplyTelemetry(name.Trim(), NormalizePercent(levels[i])))
                .Where(supply => IsLabel(supply.Name)).ToArray();
        return printerSupply.SelectMany(ParsePrinterSupply).ToArray();
    }

    internal static DeviceSupplyTelemetry[] ParsePrinterSupply(string text)
    {
        var fields = ParseOctetFields(text);
        if (fields.Count == 0) return [];
        if (fields.TryGetValue("type", out var type) && type.Contains("waste", StringComparison.OrdinalIgnoreCase))
            return [];
        fields.TryGetValue("colorantName", out var color);
        fields.TryGetValue("markerName", out var marker);
        var name = new[] { marker, color, type }.FirstOrDefault(value => value is not null && IsLabel(value));
        if (name is null) return [];
        int? percent = null;
        if (TryInt(fields, "level", out var level) && TryInt(fields, "maxcapacity", out var max) && max > 0 && level >= 0)
            percent = level > max ? null : Math.Clamp((int)Math.Round(level * 100d / max), 0, 100);
        return [new DeviceSupplyTelemetry(name, percent)];
    }

    internal static RawTray? ParseInputTray(string text)
    {
        var fields = ParseOctetFields(text);
        if (!fields.TryGetValue("name", out var name) || !IsLabel(name)) return null;
        fields.TryGetValue("type", out var type);
        int? level = TryInt(fields, "level", out var lv) ? lv : null;
        int? capacity = TryInt(fields, "maxcapacity", out var cap) ? cap : null;
        return new RawTray(name, type ?? "", level, capacity);
    }

    private static string? ResolveTrayId(RawTray tray, IReadOnlyList<string> sources, string[]? trayIds,
        HashSet<string> used)
    {
        if (PaperTrays.IsManual(tray.Name) || PaperTrays.IsManual(tray.Type) ||
            tray.Name.Contains("bypass", StringComparison.OrdinalIgnoreCase))
        {
            var bypass = trayIds?.FirstOrDefault(id => !used.Contains(id) && (PaperTrays.IsManual(id) ||
                id.Contains("bypass", StringComparison.OrdinalIgnoreCase) ||
                id.Contains("by-pass", StringComparison.OrdinalIgnoreCase) ||
                id.Contains("manual", StringComparison.OrdinalIgnoreCase)));
            if (bypass is not null) return bypass;
            if (sources.Any(s => s.Equals("by-pass-tray", StringComparison.OrdinalIgnoreCase)))
                return "by-pass-tray";
        }

        var index = IndexFromName(tray.Name);
        if (index is { } n)
        {
            var ippId = $"ipp:tray-{n}";
            if (trayIds?.Contains(ippId) == true && !used.Contains(ippId)) return ippId;
            var driver = trayIds?.FirstOrDefault(id => !used.Contains(id) && IndexFromName(id) == n);
            if (driver is not null) return driver;
            if (sources.Contains($"tray-{n}") && !used.Contains(ippId)) return ippId;
        }

        return trayIds?.FirstOrDefault(id => !used.Contains(id) &&
            string.Equals(id, tray.Name, StringComparison.OrdinalIgnoreCase)) ?? tray.Name;
    }

    private static int? IndexFromName(string name)
    {
        var digits = new string(name.Where(char.IsDigit).ToArray());
        return int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out var n) && n > 0 ? n : null;
    }

    private static bool IsVirtualAuto(string name, string type) =>
        PaperTrays.IsAuto(name) || PaperTrays.IsAuto(type) || name.Equals("auto", StringComparison.OrdinalIgnoreCase);

    private static int? NormalizePercent(int? level) => level is >= 0 and <= 100 ? level : null;

    // Labels are untrusted text. Only expose names, never an embedded URI or address.
    private static bool IsLabel(string value) => value.Length is > 0 and <= 128 &&
        value.All(c => char.IsLetterOrDigit(c) || c is ' ' or '-' or '_' or '(' or ')' or '+' or '#');

    private static bool TryInt(Dictionary<string, string> fields, string key, out int value)
    {
        value = 0;
        return fields.TryGetValue(key, out var text) &&
               int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out value);
    }

    private static Dictionary<string, string> ParseOctetFields(string text)
    {
        var fields = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var part in text.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var eq = part.IndexOf('=');
            if (eq <= 0) continue;
            var key = part[..eq].Trim();
            var val = part[(eq + 1)..].Trim();
            if (key.Length > 0) fields.TryAdd(key, val);
        }
        return fields;
    }

    internal sealed record RawTray(string Name, string Type, int? Level, int? Capacity);
}
