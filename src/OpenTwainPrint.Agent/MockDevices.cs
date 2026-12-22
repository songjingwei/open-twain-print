namespace OpenTwainPrint.Agent;

internal static class MockDevices
{
    public const string DeviceId = "mock-01";

    public static readonly DeviceDto[] All =
    [
        new(DeviceId, "模拟复合机", "online", Mock: true),
    ];

    public static readonly CapabilitiesDto Capabilities = new(
        Dpi: [150, 300],
        ColorModes: ["grayscale", "color"],
        PaperSources: ["feeder"],
        PageSizes: ["A4"],
        Formats: ["jpeg"],
        PaperTrays: ["byPassTray"],
        MaxPages: 50);

    public static DeviceDto? Find(string deviceId) =>
        string.Equals(deviceId, DeviceId, StringComparison.Ordinal) ? All[0] : null;
}
