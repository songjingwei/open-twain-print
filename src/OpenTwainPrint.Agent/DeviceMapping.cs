using OpenTwainPrint.Core;

namespace OpenTwainPrint.Agent;

internal static class DeviceMapping
{
    public static DeviceDto ToDto(DeviceAdapter adapter) =>
        new(adapter.DeviceId, adapter.Name, adapter.Status, adapter.Mock,
            !adapter.DiscoveryOnly && adapter.Scanner is not null,
            !adapter.DiscoveryOnly && adapter.Printer is not null,
            adapter.ConnectionType, adapter.Protocol, adapter.Manufacturer, adapter.Model, adapter.DriverName,
            adapter.DiscoveryOnly);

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
            capabilities.MockPrintScenarios,
            capabilities.ScanSources,
            capabilities.JpegQualityRange,
            capabilities.PrintOptions,
            capabilities.ScanPaperSizes,
            capabilities.PrintPaperSizes,
            capabilities.ScanControls);
}
