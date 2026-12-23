using SkiaSharp;

namespace OpenTwainPrint.Core;

internal static class MockScanImageGenerator
{
    public static byte[] CreateJpeg(int sequence, int totalPages, int dpi, string colorMode, int jpegQuality)
    {
        var width = (int)Math.Round(210.0 / 25.4 * dpi);
        var height = (int)Math.Round(297.0 / 25.4 * dpi);
        using var surface = SKSurface.Create(new SKImageInfo(width, height));
        var canvas = surface.Canvas;
        canvas.Clear(SKColors.White);
        canvas.Scale(dpi / 25.4f);
        MockWorksheet.DrawSheet(canvas, sequence, totalPages, dpi, colorMode == "color");
        using var image = surface.Snapshot();
        using var data = image.Encode(SKEncodedImageFormat.Jpeg, Math.Clamp(jpegQuality, 1, 100));
        return data.ToArray();
    }
}
