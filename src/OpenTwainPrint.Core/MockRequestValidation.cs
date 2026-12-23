using System.Text.Json;

namespace OpenTwainPrint.Core;

internal sealed record MockScanOptions(
    int Dpi,
    string ColorMode,
    int MockPages,
    int MockFaultPage,
    int JpegQuality,
    string MockScenario);

internal sealed record MockPrintOptions(string MockScenario);

internal static class MockRequestValidation
{
    public static readonly string[] AllowedScanScenarios =
        ["normal", "jam", "offline", "busy"];

    public static readonly string[] AllowedPrintScenarios =
        ["normal", "offline", "outOfPaper", "unknown", "busy"];

    public static void ValidateScan(JsonElement request)
    {
        _ = GetScanOptions(request);
    }

    public static MockScanOptions GetScanOptions(JsonElement request)
    {
        if (request.ValueKind != JsonValueKind.Object)
        {
            throw new JobException(400, "validation.invalidRequest", "Scan request must be a JSON object.");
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
        if (mockPages < 1 || mockPages > MockWorksheet.MaxPages)
        {
            throw new JobException(400, "validation.invalidRequest", $"mockPages must be between 1 and {MockWorksheet.MaxPages}.");
        }

        var scenario = ParseScenario(options, "mockScenario", AllowedScanScenarios);

        var mockFaultPage = 1;
        if (options.TryGetProperty("mockFaultPage", out var faultElement))
        {
            mockFaultPage = RequireInt(faultElement);
            if (mockFaultPage < 1 || mockFaultPage > mockPages)
            {
                throw new JobException(400, "validation.invalidRequest", "mockFaultPage must be between 1 and mockPages.");
            }

            if (scenario is not ("jam" or "offline"))
            {
                throw new JobException(400, "validation.invalidRequest", "mockFaultPage applies only to jam and offline scenarios.");
            }
        }

        var jpegQuality = options.TryGetProperty("jpegQuality", out var jpegQualityElement)
            ? RequireInt(jpegQualityElement)
            : 85;
        if (jpegQuality < 1 || jpegQuality > 100)
        {
            throw new JobException(400, "validation.invalidRequest", "jpegQuality must be between 1 and 100.");
        }

        if (scenario is "busy")
        {
            throw new JobException(409, JobErrorCodes.DeviceBusy, "Mock scanner is busy.");
        }

        return new MockScanOptions(dpi, colorMode, mockPages, mockFaultPage, jpegQuality, scenario);
    }

    public static void ValidatePrint(JsonElement request)
    {
        _ = GetPrintOptions(request);
    }

    public static MockPrintOptions GetPrintOptions(JsonElement request)
    {
        if (request.ValueKind != JsonValueKind.Object)
        {
            throw new JobException(400, "validation.invalidRequest", "Print metadata must be a JSON object.");
        }

        if (!request.TryGetProperty("options", out var options) || options.ValueKind != JsonValueKind.Object)
        {
            throw new JobException(400, "validation.invalidRequest", "Print options are required.");
        }

        if (options.TryGetProperty("mockPages", out _) || options.TryGetProperty("mockFaultPage", out _))
        {
            throw new JobException(400, "validation.invalidRequest", "Print options cannot include mockPages or mockFaultPage.");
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
        if (offsetX < -10 || offsetX > 10 || offsetY < -10 || offsetY > 10)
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

        var scenario = ParseScenario(options, "mockScenario", AllowedPrintScenarios);

        if (scenario is "busy")
        {
            throw new JobException(409, JobErrorCodes.DeviceBusy, "Mock printer is busy.");
        }

        return new MockPrintOptions(scenario);
    }

    private static string ParseScenario(JsonElement options, string name, string[] allowed)
    {
        if (!options.TryGetProperty(name, out var value) || value.ValueKind == JsonValueKind.Null)
        {
            return "normal";
        }

        if (value.ValueKind != JsonValueKind.String)
        {
            throw new JobException(400, "validation.invalidRequest", $"{name} must be a string.");
        }

        var scenario = value.GetString()!;
        if (allowed.Contains(scenario, StringComparer.Ordinal))
        {
            return scenario;
        }

        throw new JobException(400, "validation.invalidRequest", $"{name} value is not supported.");
    }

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
