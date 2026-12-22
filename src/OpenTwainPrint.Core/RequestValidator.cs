using System.Text.Json;

namespace OpenTwainPrint.Core;

internal sealed record ValidatedScanRequest(
    string DeviceId,
    int Dpi,
    string ColorMode,
    string PaperSource,
    string PageSizeName,
    string Format,
    int MockPages,
    int JpegQuality,
    string CanonicalOptionsJson);

internal sealed record ValidatedPrintRequest(
    string DeviceId,
    string PaperTray,
    double WidthMm,
    double HeightMm,
    string Scaling,
    double OffsetXmm,
    double OffsetYmm,
    int Copies,
    bool Duplex,
    bool Color,
    string CanonicalOptionsJson);

internal static class RequestValidator
{
    public const string MockDeviceId = "mock-01";

    public static ValidatedScanRequest ValidateScan(JsonElement request)
    {
        if (request.ValueKind != JsonValueKind.Object)
        {
            throw new JobException(400, "validation.invalidRequest", "Scan request must be a JSON object.");
        }

        var deviceId = RequireString(request, "deviceId");
        if (!string.Equals(deviceId, MockDeviceId, StringComparison.Ordinal))
        {
            throw new JobException(400, "device.notFound", "Only mock-01 is available in mock mode.");
        }

        if (!request.TryGetProperty("options", out var options) || options.ValueKind != JsonValueKind.Object)
        {
            throw new JobException(400, "validation.invalidRequest", "Scan options are required.");
        }

        var dpi = RequireInt(options, "dpi");
        if (dpi is not 150 and not 300)
        {
            throw new JobException(400, "device.capabilityMismatch", "dpi must be 150 or 300.");
        }

        var colorMode = RequireString(options, "colorMode");
        if (colorMode is not "grayscale" and not "color")
        {
            throw new JobException(400, "device.capabilityMismatch", "colorMode must be grayscale or color.");
        }

        var paperSource = RequireString(options, "paperSource");
        if (!string.Equals(paperSource, "feeder", StringComparison.Ordinal))
        {
            throw new JobException(400, "device.capabilityMismatch", "paperSource must be feeder.");
        }

        var format = RequireString(options, "format");
        if (!string.Equals(format, "jpeg", StringComparison.Ordinal))
        {
            throw new JobException(400, "device.capabilityMismatch", "format must be jpeg.");
        }

        if (!options.TryGetProperty("pageSize", out var pageSize) || pageSize.ValueKind != JsonValueKind.Object)
        {
            throw new JobException(400, "validation.invalidRequest", "pageSize is required.");
        }

        var pageSizeName = RequireString(pageSize, "name");
        if (!string.Equals(pageSizeName, "A4", StringComparison.Ordinal))
        {
            throw new JobException(400, "device.capabilityMismatch", "pageSize.name must be A4.");
        }

        var mockPages = options.TryGetProperty("mockPages", out var mockPagesElement)
            ? RequireInt(mockPagesElement)
            : 3;
        if (mockPages is < 1 or > 50)
        {
            throw new JobException(400, "validation.invalidRequest", "mockPages must be between 1 and 50.");
        }

        var jpegQuality = options.TryGetProperty("jpegQuality", out var jpegQualityElement)
            ? RequireInt(jpegQualityElement)
            : 85;
        if (jpegQuality is < 1 or > 100)
        {
            throw new JobException(400, "validation.invalidRequest", "jpegQuality must be between 1 and 100.");
        }

        var canonical = RequestCanonicalizer.CanonicalizeJson(request);
        return new ValidatedScanRequest(
            deviceId,
            dpi,
            colorMode,
            paperSource,
            pageSizeName,
            format,
            mockPages,
            jpegQuality,
            canonical);
    }

    public static ValidatedPrintRequest ValidatePrint(JsonElement request, byte[]? pdf)
    {
        if (pdf is null or { Length: 0 })
        {
            throw new JobException(400, "validation.invalidRequest", "Print jobs require a PDF payload.");
        }

        if (!IsPdf(pdf))
        {
            throw new JobException(400, "validation.invalidRequest", "PDF payload is not a valid PDF document.");
        }

        if (request.ValueKind != JsonValueKind.Object)
        {
            throw new JobException(400, "validation.invalidRequest", "Print metadata must be a JSON object.");
        }

        var deviceId = RequireString(request, "deviceId");
        if (!string.Equals(deviceId, MockDeviceId, StringComparison.Ordinal))
        {
            throw new JobException(400, "device.notFound", "Only mock-01 is available in mock mode.");
        }

        if (!request.TryGetProperty("options", out var options) || options.ValueKind != JsonValueKind.Object)
        {
            throw new JobException(400, "validation.invalidRequest", "Print options are required.");
        }

        var paperTray = RequireString(options, "paperTray");
        if (!string.Equals(paperTray, "byPassTray", StringComparison.Ordinal))
        {
            throw new JobException(400, "device.capabilityMismatch", "paperTray must be byPassTray.");
        }

        if (!options.TryGetProperty("mediaSize", out var mediaSize) || mediaSize.ValueKind != JsonValueKind.Object)
        {
            throw new JobException(400, "validation.invalidRequest", "mediaSize is required.");
        }

        var widthMm = RequireDouble(mediaSize, "widthMm");
        var heightMm = RequireDouble(mediaSize, "heightMm");
        if (widthMm != 210 || heightMm != 297)
        {
            throw new JobException(400, "device.capabilityMismatch", "mediaSize must be A4 (210x297 mm).");
        }

        var scaling = RequireString(options, "scaling");
        if (!string.Equals(scaling, "none", StringComparison.Ordinal))
        {
            throw new JobException(400, "device.capabilityMismatch", "scaling must be none.");
        }

        if (!options.TryGetProperty("offsetMm", out var offsetMm) || offsetMm.ValueKind != JsonValueKind.Object)
        {
            throw new JobException(400, "validation.invalidRequest", "offsetMm is required.");
        }

        var offsetX = RequireDouble(offsetMm, "x");
        var offsetY = RequireDouble(offsetMm, "y");
        if (offsetX is < -10 or > 10 || offsetY is < -10 or > 10)
        {
            throw new JobException(400, "device.capabilityMismatch", "offsetMm must be within -10..10 mm.");
        }

        var copies = RequireInt(options, "copies");
        if (copies != 1)
        {
            throw new JobException(400, "device.capabilityMismatch", "copies must be 1.");
        }

        var duplex = RequireBool(options, "duplex");
        if (duplex)
        {
            throw new JobException(400, "device.capabilityMismatch", "duplex must be false.");
        }

        var color = RequireBool(options, "color");
        if (!color)
        {
            throw new JobException(400, "device.capabilityMismatch", "color must be true for mock print.");
        }

        var canonical = RequestCanonicalizer.CanonicalizeJson(request);
        return new ValidatedPrintRequest(
            deviceId,
            paperTray,
            widthMm,
            heightMm,
            scaling,
            offsetX,
            offsetY,
            copies,
            duplex,
            color,
            canonical);
    }

    private static bool IsPdf(byte[] pdf) =>
        pdf.Length >= 5 &&
        pdf[0] == (byte)'%' &&
        pdf[1] == (byte)'P' &&
        pdf[2] == (byte)'D' &&
        pdf[3] == (byte)'F';

    private static string RequireString(JsonElement parent, string name)
    {
        if (!parent.TryGetProperty(name, out var value) || value.ValueKind != JsonValueKind.String)
        {
            throw new JobException(400, "validation.invalidRequest", $"{name} must be a string.");
        }

        var text = value.GetString()!;
        if (string.IsNullOrWhiteSpace(text))
        {
            throw new JobException(400, "validation.invalidRequest", $"{name} must not be empty.");
        }

        return text;
    }

    private static int RequireInt(JsonElement parent, string name)
    {
        if (!parent.TryGetProperty(name, out var value))
        {
            throw new JobException(400, "validation.invalidRequest", $"{name} is required.");
        }

        return RequireInt(value);
    }

    private static int RequireInt(JsonElement value)
    {
        if (value.ValueKind != JsonValueKind.Number || !value.TryGetInt32(out var number))
        {
            throw new JobException(400, "validation.invalidRequest", "Expected an integer value.");
        }

        return number;
    }

    private static double RequireDouble(JsonElement parent, string name)
    {
        if (!parent.TryGetProperty(name, out var value) || value.ValueKind != JsonValueKind.Number)
        {
            throw new JobException(400, "validation.invalidRequest", $"{name} must be a number.");
        }

        return value.GetDouble();
    }

    private static bool RequireBool(JsonElement parent, string name)
    {
        if (!parent.TryGetProperty(name, out var value) ||
            (value.ValueKind != JsonValueKind.True && value.ValueKind != JsonValueKind.False))
        {
            throw new JobException(400, "validation.invalidRequest", $"{name} must be a boolean.");
        }

        return value.GetBoolean();
    }
}
