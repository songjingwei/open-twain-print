using OpenTwainPrint.Core;

namespace OpenTwainPrint.Agent;

internal static class DeviceMapping
{
    public static DeviceDto ToDto(DeviceAdapter adapter) => ToDto(adapter, null);

    public static DeviceDto ToDto(DeviceAdapter adapter, DeviceLiveSnapshot? live) =>
        new(adapter.DeviceId, adapter.Name, live?.Status ?? adapter.Status, adapter.Mock,
            !adapter.DiscoveryOnly && adapter.Scanner is not null,
            !adapter.DiscoveryOnly && adapter.Printer is not null,
            adapter.ConnectionType, adapter.Protocol, adapter.Manufacturer, adapter.Model, adapter.DriverName,
            adapter.DiscoveryOnly, live?.Telemetry, adapter.RelatedDeviceId);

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
