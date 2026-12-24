using SkiaSharp;

namespace OpenTwainPrint.Core;

internal static class MockScanImageGenerator
{
    public static byte[] CreateJpeg(int sequence, int totalPages, int dpi, string colorMode, int jpegQuality, MediaSize? pageSize = null)
    {
        pageSize ??= new(210, 297);
        var width = (int)Math.Round(pageSize.WidthMm / 25.4 * dpi);
        var height = (int)Math.Round(pageSize.HeightMm / 25.4 * dpi);
        using var surface = SKSurface.Create(new SKImageInfo(width, height));
        var canvas = surface.Canvas;
        canvas.Clear(SKColors.White);
        canvas.Scale(dpi / 25.4f);
        var scale = Math.Min(pageSize.WidthMm / 210, pageSize.HeightMm / 297);
        canvas.Translate((float)((pageSize.WidthMm - 210 * scale) / 2), (float)((pageSize.HeightMm - 297 * scale) / 2));
        canvas.Scale((float)scale);
        var label = pageSize is { WidthMm: 210, HeightMm: 297 } ? "A4" : $"{pageSize.WidthMm:0.##} x {pageSize.HeightMm:0.##} mm";
        MockWorksheet.DrawSheet(canvas, sequence, totalPages, dpi, colorMode == "color", label);
        using var image = surface.Snapshot();
        using var data = image.Encode(SKEncodedImageFormat.Jpeg, Math.Clamp(jpegQuality, 1, 100));
        return data.ToArray();
    }
}
