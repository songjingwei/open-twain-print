using System.Text.Json;
using static OpenTwainPrint.Core.JobRequestFields;

namespace OpenTwainPrint.Core;

internal sealed record MockScanOptions(
    int Dpi, string ColorMode, int MockPages, int MockFaultPage, int JpegQuality, string MockScenario, MediaSize PageSize);

internal sealed record PrintRequest(string PaperTray, MediaSize MediaSize, string Scaling,
    (double X, double Y) OffsetMm, int Copies, bool Duplex, bool Color, string MockScenario);

internal static class RequestValidation
{
    public static readonly string[] AllowedScanScenarios = ["normal", "jam", "offline", "busy"];
    public static readonly string[] AllowedPrintScenarios = ["normal", "offline", "outOfPaper", "unknown", "busy"];

    public static MockScanOptions GetScanOptions(JsonElement request, DeviceCapabilities caps)
    {
        var options = ReadOptions(request, "dpi", "colorMode", "paperSource", "pageSize", "format",
            "mockPages", "mockFaultPage", "jpegQuality", "mockScenario");
        var dpi = RequireInt(options, "dpi");
        var colorMode = RequireString(options, "colorMode");
        RequireSupported(caps.Dpi.Contains(dpi), "dpi");
        RequireSupported(caps.ColorModes.Contains(colorMode), "colorMode");
        RequireSupported(caps.PaperSources.Contains(RequireString(options, "paperSource")), "paperSource");
        RequireSupported(caps.Formats.Contains(RequireString(options, "format")), "format");
        var (_, pageSize) = ReadScanSize(options, caps.ScanPaperSizes!);

        var mockPages = RequireInt(options, "mockPages", 3);
        if (mockPages < 1 || mockPages > caps.MaxPages)
        {
            throw Invalid($"mockPages must be between 1 and {caps.MaxPages}.");
        }

        var scenario = ParseScenario(options, caps.MockScanScenarios!);
        var mockFaultPage = RequireInt(options, "mockFaultPage", 1);
        if (mockFaultPage < 1 || mockFaultPage > mockPages)
        {
            throw Invalid("mockFaultPage must be between 1 and mockPages.");
        }
        if (options.TryGetProperty("mockFaultPage", out _) && scenario is not ("jam" or "offline"))
        {
            throw Invalid("mockFaultPage applies only to jam and offline scenarios.");
        }

        var jpegQuality = RequireInt(options, "jpegQuality", 85);
        if (caps.JpegQualityRange?.Contains(jpegQuality) != true)
        {
            throw Invalid("jpegQuality is outside the supported range.");
        }
        if (scenario == "busy")
        {
            throw new JobException(409, JobErrorCodes.DeviceBusy, "Mock scanner is busy.");
        }
        return new MockScanOptions(dpi, colorMode, mockPages, mockFaultPage, jpegQuality, scenario, pageSize);
    }

    public static PrintRequest GetPrintOptions(JsonElement request, DeviceCapabilities caps)
    {
        var options = ReadOptions(request, "paperTray", "mediaSize", "scaling", "offsetMm", "copies",
            "duplex", "color", "mockScenario");
        var media = RequireObject(options, "mediaSize", "widthMm", "heightMm");
        var offset = RequireObject(options, "offsetMm", "x", "y");
        if (caps.MockPrintScenarios is null && options.TryGetProperty("mockScenario", out _))
            throw Invalid("mockScenario is only supported on simulated devices.");
        var settings = new PrintRequest(
            RequireString(options, "paperTray"),
            ReadDimensions(media),
            RequireString(options, "scaling"),
            (RequireDouble(offset, "x"), RequireDouble(offset, "y")),
            RequireInt(options, "copies"), RequireBool(options, "duplex"), RequireBool(options, "color"),
            ParseScenario(options, caps.MockPrintScenarios ?? []));

        var print = caps.PrintOptions!;
        RequireSupported(caps.PaperTrays.Contains(settings.PaperTray), "paperTray");
        RequireSupported(print.MediaSizes.Contains(settings.MediaSize) || FitsCustomRange(settings.MediaSize, caps.PrintPaperSizes!), "mediaSize");
        RequireSupported(print.ScalingModes.Contains(settings.Scaling), "scaling");
        RequireSupported(print.OffsetMm.Contains(settings.OffsetMm.X) && print.OffsetMm.Contains(settings.OffsetMm.Y), "offsetMm");
        RequireSupported(print.Copies.Contains(settings.Copies), "copies");
        RequireSupported(print.Duplex.Contains(settings.Duplex), "duplex");
        RequireSupported(print.Color.Contains(settings.Color), "color");
        if (settings.MockScenario == "busy")
        {
            throw new JobException(409, JobErrorCodes.DeviceBusy, "Mock printer is busy.");
        }
        return settings;
    }

    private static void RequireSupported(bool supported, string name)
    {
        if (!supported)
        {
            throw new JobException(400, "device.capabilityMismatch", $"Unsupported {name} for this device.");
        }
    }

    private static string ParseScenario(JsonElement options, string[] allowed)
    {
        if (!options.TryGetProperty("mockScenario", out var value) || value.ValueKind == JsonValueKind.Null)
            return "normal";
        var scenario = RequireString(options, "mockScenario");
        return allowed.Contains(scenario) ? scenario : throw Invalid("mockScenario value is not supported.");
    }

    private static bool RequireBool(JsonElement parent, string name) =>
        parent.TryGetProperty(name, out var value) && value.ValueKind is JsonValueKind.True or JsonValueKind.False
            ? value.GetBoolean() : throw Invalid($"{name} must be a boolean.");
}
