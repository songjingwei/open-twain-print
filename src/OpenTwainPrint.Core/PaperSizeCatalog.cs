using System.Reflection;
using NAPS2.Images;
using NAPS2.Scan;

namespace OpenTwainPrint.Core;

internal static class PaperSizeCatalog
{
    // NAPS2 exposes named presets as public static fields, not a per-device list.
    private static readonly Dictionary<string, PageSize> NativePresets = typeof(PageSize)
        .GetFields(BindingFlags.Public | BindingFlags.Static).Where(field => field.FieldType == typeof(PageSize))
        .ToDictionary(field => field.Name, field => (PageSize)field.GetValue(null)!, StringComparer.Ordinal);
    private static readonly Dictionary<string, PageSize> Presets = BuildPresets();

    private static Dictionary<string, PageSize> BuildPresets()
    {
        var sizes = new Dictionary<string, PageSize>(StringComparer.Ordinal)
        {
            ["A4"] = PageSize.A4, ["A5"] = PageSize.A5,
        };
        foreach (var preset in NativePresets) sizes.TryAdd(preset.Key, preset.Value);

        // Common formats without SDK constants use their nominal physical dimensions.
        void Add(string name, decimal width, decimal height) =>
            sizes.TryAdd(name, new PageSize(width, height, PageSizeUnit.Millimetre));
        Add("A0", 841, 1189);
        Add("A1", 594, 841);
        Add("A2", 420, 594);
        Add("A6", 105, 148);
        Add("A7", 74, 105);
        Add("A8", 52, 74);
        Add("B3", 353, 500);
        Add("B6", 125, 176);
        Add("JIS B4", 257, 364);
        Add("JIS B5", 182, 257);
        Add("JIS B6", 128, 182);
        Add("Tabloid", 279.4m, 431.8m);
        Add("Executive", 184.15m, 266.7m);
        Add("Statement", 139.7m, 215.9m);
        Add("Folio", 215.9m, 330.2m);
        Add("4x6", 101.6m, 152.4m);
        Add("5x7", 127, 177.8m);
        Add("8x10", 203.2m, 254);
        return sizes;
    }

    public static PageSize Named(string name) => Presets[name];

    private static PaperSizeInfo[] Matching(Func<string, PageSize, bool> fits) => Presets
        .Where(p => fits(p.Key, p.Value))
        .Select(p => new PaperSizeInfo(p.Key, (double)p.Value.WidthInMm, (double)p.Value.HeightInMm)).ToArray();

    public static PaperSizeCapabilities Mock()
    {
        // At 300 dpi the largest raster is 3508 x 4961 pixels. Render one page at a time.
        var range = new CustomPaperSizeRange(297, 420, 50, 50);
        var sizes = Matching((_, size) => range.Contains(new((double)size.WidthInMm, (double)size.HeightInMm)));
        return new(sizes, [range], "mock");
    }

    public static PaperSizeCapabilities ForScanner(PageSizeCaps? caps, CustomPaperSizeRange? esclRange = null)
    {
        if (esclRange is not null)
        {
            var custom = caps?.SupportsCustomPageSize != false;
            var presets = Matching((name, size) => (custom || NativePresets.ContainsKey(name)) &&
                esclRange.Contains(new((double)size.WidthInMm, (double)size.HeightInMm)));
            return new(presets, custom ? [esclRange] : [], "esclScannerCapabilities");
        }
        if (caps?.ScanArea is not { WidthInMm: > 0, HeightInMm: > 0 } area)
            return new([new("A4", 210, 297)], [], "fallback");

        var range = new CustomPaperSizeRange((double)area.WidthInMm, (double)area.HeightInMm);
        // Respect NAPS2's device rounding tolerance for its named presets only.
        var sizes = Matching((name, size) => NativePresets.ContainsKey(name) ? caps.Fits(size) :
            caps.SupportsCustomPageSize && range.Contains(new((double)size.WidthInMm, (double)size.HeightInMm)));
        return new(sizes, caps.SupportsCustomPageSize ? [range] : [], "naps2ScanArea");
    }

    public static PaperSizeCapabilities? Union(PaperSizeCapabilities[] sources)
    {
        if (sources.Length == 0) return null;
        // Keep separate rectangles. Combining width and height maxima could advertise an impossible size.
        return new(sources.SelectMany(s => s.Sizes).Distinct().ToArray(),
            sources.SelectMany(s => s.CustomRanges).Distinct().ToArray(),
            sources.All(s => s.Source == sources[0].Source) ? sources[0].Source : "mixed");
    }
}
