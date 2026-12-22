using SkiaSharp;

namespace OpenTwainPrint.Core;

internal static class MockScanImageGenerator
{
    public static byte[] CreateJpeg(int sequence, int totalPages, int dpi, string colorMode, int jpegQuality)
    {
        var width = Math.Max(1, (int)Math.Round(210.0 / 25.4 * dpi));
        var height = Math.Max(1, (int)Math.Round(297.0 / 25.4 * dpi));
        using var surface = SKSurface.Create(new SKImageInfo(width, height));
        var canvas = surface.Canvas;
        canvas.Clear(SKColors.White);

        using var borderPaint = new SKPaint
        {
            Color = SKColors.LightGray,
            Style = SKPaintStyle.Stroke,
            StrokeWidth = Math.Max(2, dpi / 100f),
            IsAntialias = true,
        };
        var margin = width * 0.08f;
        canvas.DrawRect(margin, margin, width - margin * 2, height - margin * 2, borderPaint);

        using var linePaint = new SKPaint
        {
            Color = new SKColor(210, 210, 210),
            StrokeWidth = Math.Max(1, dpi / 150f),
            IsAntialias = true,
        };
        for (var line = 0; line < 14; line++)
        {
            var y = margin + 80 + line * (height - margin * 2 - 160) / 14f;
            canvas.DrawLine(margin + 20, y, width - margin - 20, y, linePaint);
        }

        var accent = colorMode == "color"
            ? new SKColor((byte)(40 + sequence * 7), (byte)(90 + sequence * 5), (byte)(160 + sequence * 3))
            : new SKColor(50, 50, 50);

        DrawText(canvas, "Mock scanned document", margin + 24, margin + 48,
            Math.Max(24, dpi * 0.12f), accent, SKFontStyle.Bold);

        var pageLabel = $"Page {sequence} / {totalPages}";
        var pageSize = Math.Max(72, dpi * 0.45f);
        var pageWidth = MeasureText(pageLabel, pageSize, SKFontStyle.Bold);
        DrawText(canvas, pageLabel, (width - pageWidth) / 2f, height * 0.52f, pageSize, accent, SKFontStyle.Bold);

        DrawText(canvas, $"DPI {dpi} · {colorMode}", margin + 24, height - margin - 24,
            Math.Max(16, dpi * 0.06f), SKColors.DimGray, SKFontStyle.Normal);

        using var image = surface.Snapshot();
        using var data = image.Encode(SKEncodedImageFormat.Jpeg, Math.Clamp(jpegQuality, 1, 100));
        return data.ToArray();
    }

    private static SKTypeface ResolveTypeface(SKFontStyle style) =>
        SKTypeface.FromFamilyName("Arial", style)
        ?? SKTypeface.FromFamilyName("DejaVu Sans", style)
        ?? SKTypeface.Default;

    private static float MeasureText(string text, float size, SKFontStyle style)
    {
        using var typeface = ResolveTypeface(style);
        using var font = new SKFont(typeface, size);
        return font.MeasureText(text);
    }

    private static void DrawText(
        SKCanvas canvas,
        string text,
        float x,
        float y,
        float size,
        SKColor color,
        SKFontStyle style)
    {
        using var typeface = ResolveTypeface(style);
        using var font = new SKFont(typeface, size);
        using var paint = new SKPaint { Color = color, IsAntialias = true };
        canvas.DrawText(text, x, y, SKTextAlign.Left, font, paint);
    }
}
