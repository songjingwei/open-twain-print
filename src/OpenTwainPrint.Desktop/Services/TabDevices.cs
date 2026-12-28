using OpenTwainPrint.Client;

namespace OpenTwainPrint.Desktop.Services;

/// <summary>
/// Filters and orders the shared device list per office tab. Real devices first;
/// mock devices stay labeled by the caller. Never auto-picks a real device.
/// </summary>
public static class TabDevices
{
    public static IReadOnlyList<DeviceDto> ForTab(IEnumerable<DeviceDto> all, string tab)
    {
        var filtered = (tab switch
        {
            "print" => all.Where(UsablePrint),
            "scan" => all.Where(UsableScan),
            _ => [],
        })
            .OrderBy(d => d.Mock)
            .ThenBy(d => d.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
        return filtered;
    }

    public static bool UsableScan(DeviceDto d) =>
        UiText.CanSubmitScan(d);

    public static bool UsablePrint(DeviceDto d) =>
        UiText.CanSubmitPrint(d);

    /// <summary>Restore a remembered id if it is still in the filtered list; otherwise none.</summary>
    public static DeviceDto? Restore(IReadOnlyList<DeviceDto> filtered, string? rememberedId)
    {
        if (string.IsNullOrEmpty(rememberedId))
            return null;
        return filtered.FirstOrDefault(d => d.DeviceId == rememberedId);
    }
}
