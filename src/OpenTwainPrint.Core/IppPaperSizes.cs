using System.Buffers.Binary;
using System.Globalization;
using System.Text;

namespace OpenTwainPrint.Core;

// RFC 8010. Only Get-Printer-Attributes and its two media attributes are needed here.
internal static class IppPaperSizes
{
    internal static byte[] GetPrinterAttributes(Uri printer)
    {
        using var stream = new MemoryStream();
        stream.Write([1, 1, 0, 0x0b, 0, 0, 0, 1, 1]); // IPP/1.1, request-id 1, operation attributes
        void Text(string text)
        {
            var bytes = Encoding.UTF8.GetBytes(text);
            Span<byte> length = stackalloc byte[2];
            BinaryPrimitives.WriteUInt16BigEndian(length, checked((ushort)bytes.Length));
            stream.Write(length);
            stream.Write(bytes);
        }
        void Attribute(byte tag, string name, string value)
        {
            stream.WriteByte(tag);
            Text(name);
            Text(value);
        }
        Attribute(0x47, "attributes-charset", "utf-8");
        Attribute(0x48, "attributes-natural-language", "en");
        Attribute(0x45, "printer-uri", printer.AbsoluteUri);
        Attribute(0x44, "requested-attributes", "media-supported");
        Attribute(0x44, "", "media-size-supported");
        stream.WriteByte(3);
        return stream.ToArray();
    }

    internal static PaperSizeCapabilities? Parse(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length < 9 || bytes[0] is not (1 or 2) || bytes[2] != 0 ||
            BinaryPrimitives.ReadInt32BigEndian(bytes[4..]) != 1) return null;
        bytes = bytes[8..];
        var names = new Dictionary<string, PaperSizeInfo>(StringComparer.Ordinal);
        var forms = new List<(int Width, int Height)>();
        var ranges = new List<CustomPaperSizeRange>();
        byte group = 0;
        string attribute = "", member = "";
        var inSize = false;
        (int Min, int Max) x = default, y = default;
        while (!bytes.IsEmpty)
        {
            var tag = bytes[0];
            bytes = bytes[1..];
            if (tag < 0x10)
            {
                if (inSize) return null;
                if (tag == 3)
                {
                    var sizes = MatchForms(forms, names.Values);
                    if (sizes.Length == 0 && ranges.Count == 0) return null;
                    return new(sizes, ranges.ToArray(), "ipp");
                }
                group = tag;
                attribute = "";
                continue;
            }
            if (!ReadField(ref bytes, out var key) || !ReadField(ref bytes, out var value)) return null;
            if (group != 4) continue; // printer-attributes-tag
            if (!key.IsEmpty) attribute = Encoding.ASCII.GetString(key);
            if (attribute == "media-supported" && tag == 0x44 && value.Length <= 255)
                AddMediaName(names, Encoding.ASCII.GetString(value));
            if (attribute != "media-size-supported") continue;
            switch (tag)
            {
                case 0x34: // beginCollection
                    if (inSize) return null;
                    inSize = true;
                    member = "";
                    x = y = default;
                    break;
                case 0x4a when inSize:
                    member = Encoding.ASCII.GetString(value);
                    break;
                case 0x21 or 0x33 when inSize: // integer or rangeOfInteger, in hundredths of a millimetre
                    if (value.Length != (tag == 0x21 ? 4 : 8)) return null;
                    var min = BinaryPrimitives.ReadInt32BigEndian(value);
                    var max = tag == 0x21 ? min : BinaryPrimitives.ReadInt32BigEndian(value[4..]);
                    if (member == "x-dimension") x = (min, max);
                    if (member == "y-dimension") y = (min, max);
                    break;
                case 0x37 when inSize: // endCollection
                    inSize = false;
                    if (x.Min <= 0 || y.Min <= 0 || x.Min > x.Max || y.Min > y.Max) break;
                    if (x.Min == x.Max && y.Min == y.Max) forms.Add((x.Min, y.Min));
                    else ranges.Add(new(x.Max / 100d, y.Max / 100d, x.Min / 100d, y.Min / 100d));
                    break;
            }
        }
        return null; // truncated response
    }

    internal static bool ReadField(ref ReadOnlySpan<byte> bytes, out ReadOnlySpan<byte> field)
    {
        field = default;
        if (bytes.Length < 2) return false;
        var length = BinaryPrimitives.ReadUInt16BigEndian(bytes);
        if (bytes.Length < length + 2) return false;
        field = bytes.Slice(2, length);
        bytes = bytes[(length + 2)..];
        return true;
    }

    // The keyword list need not follow collection order. Match PWG dimensions to the
    // driver's actual hundredths, allowing truncation or rounding of fractional inches.
    private static PaperSizeInfo[] MatchForms(List<(int Width, int Height)> forms, IEnumerable<PaperSizeInfo> names)
    {
        var dimensions = forms.ToHashSet();
        var labels = new Dictionary<(int, int), List<string>>();
        var unmatched = new List<PaperSizeInfo>();
        foreach (var size in names)
        {
            var w = (decimal)size.WidthMm * 100;
            var h = (decimal)size.HeightMm * 100;
            var key = ((int)w, (int)h);
            if (!dimensions.Contains(key)) key = ((int)Math.Round(w), (int)Math.Round(h));
            if (!dimensions.Contains(key))
            {
                unmatched.Add(size); // Some printers only supply media-supported keywords.
                continue;
            }
            if (!labels.TryGetValue(key, out var aliases)) labels[key] = aliases = [];
            aliases.Add(size.Name);
        }
        var result = new List<PaperSizeInfo>();
        foreach (var form in forms.Distinct())
        {
            var width = form.Width / 100d;
            var height = form.Height / 100d;
            if (labels.TryGetValue(form, out var aliases))
                result.AddRange(aliases.Select(name => new PaperSizeInfo(name, width, height)));
            else result.Add(new(FormattableString.Invariant($"{width} × {height} mm"), width, height));
        }
        result.AddRange(unmatched);
        return result.ToArray();
    }

    private static void AddMediaName(Dictionary<string, PaperSizeInfo> names, string keyword)
    {
        if (keyword.StartsWith("custom_min_", StringComparison.OrdinalIgnoreCase) ||
            keyword.StartsWith("custom_max_", StringComparison.OrdinalIgnoreCase) || keyword.Length < 5) return;
        var scale = keyword.EndsWith("mm", StringComparison.Ordinal) ? 100 :
            keyword.EndsWith("in", StringComparison.Ordinal) ? 2540 : 0;
        var start = keyword.LastIndexOf('_') + 1;
        if (scale == 0 || start == 0 || start >= keyword.Length - 2) return;
        var parts = keyword[start..^2].Split('x');
        if (parts.Length != 2 || !decimal.TryParse(parts[0], NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var w) ||
            !decimal.TryParse(parts[1], NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var h) ||
            w is <= 0 or > 800000 || h is <= 0 or > 800000) return;
        names.TryAdd(keyword, new(keyword, (double)(w * scale / 100), (double)(h * scale / 100)));
    }
}
