namespace OpenTwainPrint.Core;

public static class PaperTrays
{
    private static readonly string[] AutoNames = ["auto", "autoselect", "automaticallyselect", "automatic", "automaticselection", "自动", "自动选择", "自动选纸", "自动选择纸盒", "自動選擇"];
    private static string Compact(string value) => value.Replace(" ", "").Replace("-", "").Replace("_", "").ToLowerInvariant();
    internal static bool IsAuto(string value) => AutoNames.Contains(Compact(value));
    internal static bool IsManual(string value) => Compact(value) is "manual" or "manualfeed" or "manualpaperfeed" or "手动送纸" or "手动进纸" or "手送纸盒" or "bypasstray";

    internal static string[] Normalize(IEnumerable<string?> sourceNames, string? auto = null)
    {
        var sources = sourceNames.Select(s => s?.Trim()).OfType<string>().Where(s => s.Length > 0 &&
            !s.Equals("default", StringComparison.OrdinalIgnoreCase)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        auto ??= sources.FirstOrDefault(IsAuto);
        return [auto ?? "default", .. sources.Where(s => s != auto && !IsAuto(s)).OrderBy(IsManual)];
    }

    public static async Task<DeviceCapabilities> ForDeviceAsync(DeviceAdapter device, CancellationToken token)
    {
        if (OperatingSystem.IsWindows() && device.Printer is WindowsPdfPrinter printer)
            return await printer.LoadTraysAsync(token).ConfigureAwait(false);
        return device.Capabilities;
    }
}
