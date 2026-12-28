using OpenTwainPrint.Client;
using OpenTwainPrint.Desktop.Services;

namespace OpenTwainPrint.Desktop.ViewModels;

public sealed class DeviceRow
{
    public DeviceRow(DeviceDto device)
    {
        Device = device;
        Group = UiText.DeviceGroup(device);
        DisplayName = device.Name;
        StatusLabel = UiText.Protocol(device.Status);
        Meta = BuildMeta(device);
    }

    public DeviceDto Device { get; }
    public string Group { get; }
    public string DisplayName { get; }
    public string StatusLabel { get; }
    public string Meta { get; }
    public string DeviceId => Device.DeviceId;
    public bool IsMock => Device.Mock;
    public bool IsDiscoveryOnly => Device.DiscoveryOnly == true;

    public override string ToString() =>
        IsMock ? $"{DisplayName}（模拟）" : IsDiscoveryOnly ? $"{DisplayName}（仅查看）" : DisplayName;

    private static string BuildMeta(DeviceDto device)
    {
        var parts = new List<string>();
        if (!string.IsNullOrEmpty(device.Protocol))
            parts.Add(UiText.Protocol(device.Protocol));
        if (!string.IsNullOrEmpty(device.ConnectionType))
            parts.Add(device.ConnectionType);
        if (!string.IsNullOrEmpty(device.Manufacturer))
            parts.Add(device.Manufacturer);
        return string.Join(" · ", parts);
    }
}
