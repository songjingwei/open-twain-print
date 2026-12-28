using PdfSharp.Drawing;
using PdfSharp.Pdf;
using SkiaSharp;

namespace OpenTwainPrint.Desktop.Tests;

internal static class DocumentFixtures
{
    public static byte[] Png(int width = 40, int height = 60, byte r = 40, byte g = 120, byte b = 80)
    {
        using var bmp = new SKBitmap(width, height, SKColorType.Bgra8888, SKAlphaType.Opaque);
        bmp.Erase(new SKColor(r, g, b));
        using var data = SKImage.FromBitmap(bmp).Encode(SKEncodedImageFormat.Png, 100);
        return data!.ToArray();
    }

    public static byte[] Jpeg(int width = 40, int height = 60) =>
        Encode(width, height, SKEncodedImageFormat.Jpeg, 90);

    public static byte[] PdfA4(int pages = 2)
    {
        using var doc = new PdfDocument();
        for (var i = 0; i < pages; i++)
        {
            var page = doc.AddPage();
            page.Width = XUnit.FromMillimeter(210);
            page.Height = XUnit.FromMillimeter(297);
            using var gfx = XGraphics.FromPdfPage(page);
            gfx.DrawRectangle(XBrushes.DarkSlateGray, 36 + i * 8, 48, 120, 80);
        }
        using var stream = new MemoryStream();
        doc.Save(stream, false);
        return stream.ToArray();
    }

    private static byte[] Encode(int width, int height, SKEncodedImageFormat format, int quality)
    {
        using var bmp = new SKBitmap(width, height);
        bmp.Erase(SKColors.SteelBlue);
        using var data = SKImage.FromBitmap(bmp).Encode(format, quality);
        return data!.ToArray();
    }
}
