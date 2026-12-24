using OpenTwainPrint.Core;

namespace OpenTwainPrint.Agent;

internal static class DeviceMapping
{
    public static DeviceDto ToDto(DeviceAdapter adapter, Access access) =>
        new(adapter.DeviceId, adapter.Name, adapter.Status, adapter.Mock,
            access.Scan && !adapter.DiscoveryOnly && adapter.Scanner is not null,
            access.Print && !adapter.DiscoveryOnly && adapter.Printer is not null,
            adapter.ConnectionType, adapter.Protocol, adapter.Manufacturer, adapter.Model, adapter.DriverName,
            adapter.DiscoveryOnly);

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
            access.Print ? capabilities.MockPrintScenarios : null,
            access.Scan ? capabilities.ScanSources : null,
            access.Scan ? capabilities.JpegQualityRange : null,
            access.Print ? capabilities.PrintOptions : null,
            access.Scan ? capabilities.ScanPaperSizes : null,
            access.Print ? capabilities.PrintPaperSizes : null);
}
