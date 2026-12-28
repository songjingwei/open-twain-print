using PdfSharp.Drawing;
using PdfSharp.Pdf;
using SkiaSharp;

namespace OpenTwainPrint.Desktop.Services.Documents;

internal static class ImagePdfBuilder
{
    public static byte[] Merge(IReadOnlyList<byte[]> images, PaperMm paper)
    {
        if (images.Count == 0)
            throw new DocumentException("没有可合并的图片");
        if (images.Count > DocumentLimits.MaxOutputPages)
            throw new DocumentException("输出不能超过 50 页");
        var physical = paper.Portrait();
        using var document = new PdfDocument();
        var widthPt = physical.WidthMm * 72.0 / 25.4;
        var heightPt = physical.HeightMm * 72.0 / 25.4;
        foreach (var bytes in images)
        {
            if (bytes.Length == 0 || bytes.Length > DocumentLimits.MaxFileBytes)
                throw new DocumentException("图片过大或为空");
            if (!ImageCodec.LooksLikeJpeg(bytes) && !ImageCodec.LooksLikePng(bytes))
                throw new DocumentException("只支持 JPG、PNG");
            using var raster = ImageCodec.Decode(bytes);
            using var jpeg = SKImage.FromBitmap(raster).Encode(SKEncodedImageFormat.Jpeg, 85)
                ?? throw new DocumentException("无法写入图片");
            var page = document.AddPage();
            page.Width = XUnit.FromPoint(widthPt);
            page.Height = XUnit.FromPoint(heightPt);
            using var gfx = XGraphics.FromPdfPage(page);
            using var image = XImage.FromStream(new MemoryStream(jpeg.ToArray()));
            var scale = Math.Min(widthPt / image.PointWidth, heightPt / image.PointHeight);
            var w = image.PointWidth * scale;
            var h = image.PointHeight * scale;
            gfx.DrawImage(image, (widthPt - w) / 2, (heightPt - h) / 2, w, h);
        }
        using var stream = new MemoryStream();
        document.Save(stream, false);
        var pdf = stream.ToArray();
        if (pdf.Length > DocumentLimits.MaxFileBytes)
            throw new DocumentException("生成的 PDF 超过 10 MB");
        return pdf;
    }
}
