using System.Security.Cryptography;
using System.Text.Json;

namespace OpenTwainPrint.Core;

public sealed record DevicePreset(string Id, string Name, string? PaperSource = null, string? PageSize = null,
    double? WidthMm = null, double? HeightMm = null, int? Dpi = null, string? ColorMode = null,
    int? JpegQuality = null, int? PageLimit = null, int? Brightness = null, int? Contrast = null,
    bool? AutoDeskew = null, bool? AutoCrop = null, bool? SkipBlankPages = null,
    string? PaperTray = null, int? Copies = null, bool? Color = null, bool? Duplex = null,
    string? DuplexEdge = null, string? Scaling = null);
public sealed record PresetFile(int Version, string Kind, DevicePreset[] Presets);
public sealed record PresetSnapshot(string Revision, PresetFile Config);

public sealed class DevicePresets(string directory)
{
    private static PresetFile Defaults(string kind) => new(1, kind, kind == "scan" ?
    [
        new("homework", "A4 单面作业", "feeder", "A4", Dpi: 300, ColorMode: "grayscale", JpegQuality: 90),
        new("exam", "A3 双面试卷", "duplex", "A3", Dpi: 300, ColorMode: "grayscale", JpegQuality: 90),
        new("card", "答题卡", "feeder", "A4", Dpi: 300, ColorMode: "blackWhite", JpegQuality: 90)
    ] : [new("overprint", "原卷红笔套印 · 单面彩色", Copies: 1, Color: true, Duplex: false, Scaling: "none")]);

    private static bool Text(string? value, int limit) => !string.IsNullOrWhiteSpace(value) &&
        value.Length <= limit && value.Trim() == value && !value.Any(char.IsControl);

    private static void Validate(string kind, PresetFile file)
    {
        if (file.Version != 1 || file.Kind != kind || file.Presets is not { Length: <= 100 }) throw JsonConfig.Invalid();
        var ids = new HashSet<string>();
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in file.Presets)
        {
            if (p is null || !Text(p.Id, 64) || !Text(p.Name, 40) || !ids.Add(p.Id) || !names.Add(p.Name)) throw JsonConfig.Invalid();
            var dimensions = p.WidthMm is > 0 && p.HeightMm is > 0;
            if ((!dimensions && (p.WidthMm != null || p.HeightMm != null)) || p.WidthMm > 100000 || p.HeightMm > 100000)
                throw JsonConfig.Invalid();
            if (kind == "scan")
            {
                if (p.PaperSource is not ("feeder" or "duplex" or "flatbed") ||
                    p.ColorMode is not ("grayscale" or "color" or "blackWhite") || p.Dpi is not (>= 75 and <= 600) ||
                    (dimensions ? p.PageSize != null : !Text(p.PageSize, 128)) || p.JpegQuality is not (>= 1 and <= 100) ||
                    p.PageLimit is < 1 or > 1000 || (p.PaperSource == "flatbed" && p.PageLimit != null) ||
                    p.Brightness is < -1000 or > 1000 || p.Contrast is < -1000 or > 1000 ||
                    p.PaperTray != null || p.Copies != null || p.Color != null || p.Duplex != null || p.DuplexEdge != null || p.Scaling != null)
                    throw JsonConfig.Invalid();
            }
            else if (p.Copies is not (>= 1 and <= 32767) || p.Color is null || p.Duplex is null ||
                p.Scaling is not ("fit" or "none") || (p.PaperTray != null && !Text(p.PaperTray, 256)) ||
                (p.Duplex.Value ? p.DuplexEdge is not ("longEdge" or "shortEdge") : p.DuplexEdge != null) ||
                p.WidthMm > p.HeightMm || p.PaperSource != null || p.PageSize != null || p.Dpi != null ||
                p.ColorMode != null || p.JpegQuality != null || p.PageLimit != null || p.Brightness != null ||
                p.Contrast != null || p.AutoDeskew != null || p.AutoCrop != null || p.SkipBlankPages != null)
                throw JsonConfig.Invalid();
        }
    }

    private static string Revision(PresetFile file) => Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(file, JsonConfig.Json)));

    public PresetSnapshot Execute(string kind, string action, JsonElement body)
    {
        if (kind is not ("scan" or "print") || action is not ("read" or "replace" or "reset") ||
            body.ValueKind != JsonValueKind.Object) throw JsonConfig.Invalid();
        var path = Path.Combine(directory, "config", kind + "-presets.json");
        lock (JsonConfig.Gate)
        {
            var current = JsonConfig.Read(path, () => Defaults(kind), file => Validate(kind, file));
            if (action == "read") return new(Revision(current), current);
            if (!body.TryGetProperty("revision", out var rev) || rev.ValueKind != JsonValueKind.String || rev.GetString() != Revision(current))
                throw new JobException(409, "config.changed", "预设已在其他窗口更新，请刷新后再操作。");
            var next = Defaults(kind);
            if (action == "replace")
            {
                if (!body.TryGetProperty("config", out var value)) throw JsonConfig.Invalid();
                try { next = value.Deserialize<PresetFile>(JsonConfig.Json) ?? throw JsonConfig.Invalid(); }
                catch (JsonException) { throw JsonConfig.Invalid(); }
            }
            Validate(kind, next);
            JsonConfig.Write(path, next);
            return new(Revision(next), next);
        }
    }
}
