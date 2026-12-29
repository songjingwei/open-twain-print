using System.Text.Json;

namespace OpenTwainPrint.Core;

internal static class JobRequestFields
{
    public static JsonElement ReadOptions(JsonElement request, params string[] fields)
    {
        RequireFields(request, ["deviceId", "options"]);
        return RequireObject(request, "options", fields);
    }

    public static JsonElement RequireObject(JsonElement parent, string name, params string[] fields)
    {
        if (!parent.TryGetProperty(name, out var value)) throw Invalid($"{name} is required.");
        RequireFields(value, fields);
        return value;
    }

    private static void RequireFields(JsonElement value, string[] fields)
    {
        if (value.ValueKind != JsonValueKind.Object) throw Invalid("Expected a JSON object.");
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var property in value.EnumerateObject())
        {
            if (!fields.Contains(property.Name) || !seen.Add(property.Name))
                throw Invalid("Unsupported or duplicate request field.");
        }
    }

    public static string RequireString(JsonElement parent, string name) =>
        parent.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String &&
        !string.IsNullOrWhiteSpace(value.GetString()) ? value.GetString()! : throw Invalid($"{name} must be a non-empty string.");

    public static int RequireInt(JsonElement parent, string name, int? fallback = null)
    {
        if (!parent.TryGetProperty(name, out var value)) return fallback ?? throw Invalid($"{name} is required.");
        return value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number)
            ? number : throw Invalid($"{name} must be an integer.");
    }

    public static int ReadPageLimit(JsonElement options, CapabilityRange range) =>
        options.TryGetProperty("pageLimit", out _) ? ReadAdjustment(options, "pageLimit", range) : 0;

    public static int ReadAdjustment(JsonElement options, string field, CapabilityRange range)
    {
        var value = RequireInt(options, field, 0);
        return range.Contains(value) ? value : throw Invalid($"{field} must be between {range.Min} and {range.Max}.");
    }

    public static bool OptionalFlag(JsonElement options, string field) =>
        options.TryGetProperty(field, out var value) && (value.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            _ => throw Invalid($"{field} must be a boolean.")
        });

    public static (string? Name, MediaSize Size) ReadScanSize(JsonElement options, PaperSizeCapabilities caps)
    {
        var page = RequireObject(options, "pageSize", "name", "widthMm", "heightMm");
        if (page.TryGetProperty("name", out _))
        {
            if (page.TryGetProperty("widthMm", out _) || page.TryGetProperty("heightMm", out _))
                throw Invalid("Specify either pageSize.name or both dimensions.");
            var name = RequireString(page, "name");
            var named = caps.Sizes.FirstOrDefault(size => size.Name == name)
                ?? throw new JobException(400, "device.capabilityMismatch", "Unsupported pageSize.name for this source.");
            return (name, new(named.WidthMm, named.HeightMm));
        }
        var size = ReadDimensions(page);
        if (!FitsCustomRange(size, caps))
            throw new JobException(400, "device.capabilityMismatch", "Unsupported custom page size for this source.");
        return (null, size);
    }

    public static MediaSize ReadDimensions(JsonElement value)
    {
        var width = RequireDouble(value, "widthMm");
        var height = RequireDouble(value, "heightMm");
        if (width <= 0 || height <= 0) throw Invalid("Paper dimensions must be positive.");
        return new(width, height);
    }

    public static bool FitsCustomRange(MediaSize size, PaperSizeCapabilities caps) =>
        caps.CustomRanges.Any(range => range.Contains(size));

    public static double RequireDouble(JsonElement parent, string name) =>
        parent.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number &&
        value.TryGetDouble(out var number) && double.IsFinite(number) ? number : throw Invalid($"{name} must be a finite number.");

    public static JobException Invalid(string message) => new(400, "validation.invalidRequest", message);
}
