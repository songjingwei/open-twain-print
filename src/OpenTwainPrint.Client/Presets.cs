namespace OpenTwainPrint.Client;

public sealed record PresetDto(string Id, string Name, string? PaperSource = null, string? PageSize = null,
    double? WidthMm = null, double? HeightMm = null, int? Dpi = null, string? ColorMode = null,
    int? JpegQuality = null, int? PageLimit = null, int? Brightness = null, int? Contrast = null,
    bool? AutoDeskew = null, bool? AutoCrop = null, bool? SkipBlankPages = null,
    string? PaperTray = null, int? Copies = null, bool? Color = null, bool? Duplex = null,
    string? DuplexEdge = null, string? Scaling = null);
public sealed record PresetConfigDto(int Version, string Kind, PresetDto[] Presets);
public sealed record PresetSnapshotDto(string Revision, PresetConfigDto Config);

public interface IPresetClient
{
    Task<PresetSnapshotDto> PresetsAsync(string kind, string action, string? revision, object? config, CancellationToken token);
}
