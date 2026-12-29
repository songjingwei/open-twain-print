namespace OpenTwainPrint.Core;

internal static class DeviceTelemetryReasons
{
    public const string MediaJam = "media-jam";
    public const string MediaEmpty = "media-empty";
    public const string MediaLow = "media-low";
    public const string DoorOpen = "door-open";
    public const string TonerLow = "toner-low";
    public const string TonerEmpty = "toner-empty";
    public const string Offline = "offline";
    public const string Paused = "paused";
    public const string OutputAreaFull = "output-area-full";
    public const string MarkerSupplyLow = "marker-supply-low";
    public const string MarkerSupplyEmpty = "marker-supply-empty";
    public const string CoverOpen = "cover-open";
    public const string InputTrayMissing = "input-tray-missing";
    public const string ScannerAdfLoaded = "adf-loaded";
    public const string ScannerAdfEmpty = "adf-empty";
    public const string ScannerAdfMisfed = "adf-misfed";
    public const string ScannerAdfJam = "adf-jam";
    public const string ScannerAdfProcessing = "adf-processing";
    public const string None = "none";

    internal static string Normalize(string raw)
    {
        var value = raw.Trim().ToLowerInvariant();
        if (value.Length > 127 || !value.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_')) return "";
        if (value.Length == 0) return value;
        var suffix = value.LastIndexOf('-');
        if (suffix > 0)
        {
            var tail = value[(suffix + 1)..];
            if (tail is "error" or "warning" or "report")
                value = value[..suffix];
        }

        return value switch
        {
            "media-needed" or "media-empty" or "input-tray-empty" => MediaEmpty,
            "media-low" => MediaLow,
            "media-jam" or "jam" => MediaJam,
            "door-open" => DoorOpen,
            "cover-open" => CoverOpen,
            "toner-low" => TonerLow,
            "toner-empty" or "toner-out" or "no-toner" => TonerEmpty,
            "marker-supply-low" => MarkerSupplyLow,
            "marker-supply-empty" => MarkerSupplyEmpty,
            "offline" => Offline,
            "paused" or "moving-to-paused" => Paused,
            "output-area-full" or "output-bin-full" => OutputAreaFull,
            "input-tray-missing" => InputTrayMissing,
            "none" => None,
            var other => other.Replace('_', '-'),
        };
    }

    internal static string[] Distinct(IEnumerable<string> reasons) =>
        reasons.Select(Normalize).Where(r => r.Length > 0 && r != None).Distinct(StringComparer.Ordinal).ToArray();
}
