using SkiaSharp;

namespace OpenTwainPrint.Desktop.Services.Documents;

internal static class PageRenderer
{
    public static byte[] RenderPage(LoadedPage page, RasterOptions options)
    {
        using var bitmap = Raster(page, options.Dpi, options.MaxEdgePx);
        return ImageCodec.Encode(bitmap, options);
    }

    public static SKBitmap Raster(LoadedPage page, int dpi, int maxEdgePx)
    {
        dpi = Math.Clamp(dpi <= 0 ? 96 : dpi, 36, 300);
        var max = Math.Max(32, maxEdgePx);
        var width = Math.Max(1, (int)Math.Round(page.WidthPt * dpi / 72.0));
        var height = Math.Max(1, (int)Math.Round(page.HeightPt * dpi / 72.0));
        var scale = Math.Min(1.0, max / (double)Math.Max(width, height));
        width = Math.Max(1, (int)Math.Round(width * scale));
        height = Math.Max(1, (int)Math.Round(height * scale));
        if (page.Kind == SourceKind.Pdf)
            return PdfDocumentReader.Render(page.Bytes, page.FilePage, width, height);
        using var source = ImageCodec.Decode(page.Bytes);
        var copy = source.Resize(new SKImageInfo(width, height), SKFilterQuality.Medium);
        return copy ?? throw new DocumentException("无法生成预览");
    }
}
