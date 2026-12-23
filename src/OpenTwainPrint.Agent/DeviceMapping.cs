using OpenTwainPrint.Core;

namespace OpenTwainPrint.Agent;

internal static class DeviceMapping
{
    public static DeviceDto ToDto(DeviceAdapter adapter, Access access) =>
        new(adapter.DeviceId, adapter.Name, adapter.Status, adapter.Mock,
            access.Scan && adapter.Scanner is not null, access.Print && adapter.Printer is not null);

    public static CapabilitiesDto ToCapabilities(DeviceCapabilities capabilities, Access access) =>
        new(
            access.Scan ? capabilities.Dpi : [],
            access.Scan ? capabilities.ColorModes : [],
            access.Scan ? capabilities.PaperSources : [],
            access.Scan ? capabilities.PageSizes : [],
            access.Scan ? capabilities.Formats : [],
            access.Print ? capabilities.PaperTrays : [],
            access.Scan ? capabilities.MaxPages : 0,
            access.Scan ? capabilities.MockScanScenarios : null,
            access.Print ? capabilities.MockPrintScenarios : null);
}
