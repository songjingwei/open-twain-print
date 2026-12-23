using OpenTwainPrint.Core;

namespace OpenTwainPrint.Agent;

internal static class DeviceMapping
{
    public static DeviceDto ToDto(DeviceAdapter adapter) =>
        new(adapter.DeviceId, adapter.Name, adapter.Status, adapter.Mock,
            adapter.Scanner is not null, adapter.Printer is not null);

    public static CapabilitiesDto ToCapabilities(DeviceCapabilities capabilities) =>
        new(
            capabilities.Dpi,
            capabilities.ColorModes,
            capabilities.PaperSources,
            capabilities.PageSizes,
            capabilities.Formats,
            capabilities.PaperTrays,
            capabilities.MaxPages,
            capabilities.MockScanScenarios,
            capabilities.MockPrintScenarios);
}

