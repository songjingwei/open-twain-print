using PdfSharp.Drawing;
using PdfSharp.Pdf;
using SkiaSharp;

namespace OpenTwainPrint.Desktop.Services.Documents;

internal static class PrintPdfBuilder
{
    public static byte[] Compose(IReadOnlyList<LoadedPage> pages, PrintLayout layout, IReadOnlyList<int> selected)
    {
        var paper = PrintLayoutMath.Physical(layout);
        var sheets = PrintLayoutMath.SheetCount(selected.Count, layout.NUp);
        if (sheets is < 1 or > DocumentLimits.MaxOutputPages)
            throw new DocumentException("输出不能超过 50 页");
        using var document = new PdfDocument();
        var widthPt = MmToPt(paper.WidthMm);
        var heightPt = MmToPt(paper.HeightMm);
        for (var sheet = 0; sheet < sheets; sheet++)
        {
            var page = document.AddPage();
            page.Width = XUnit.FromPoint(widthPt);
            page.Height = XUnit.FromPoint(heightPt);
            using var gfx = XGraphics.FromPdfPage(page);
            DrawSheet(gfx, pages, selected, sheet, layout, widthPt, heightPt);
        }
        using var stream = new MemoryStream();
        document.Save(stream, false);
        var pdf = stream.ToArray();
        if (pdf.Length > DocumentLimits.MaxFileBytes)
            throw new DocumentException("生成的 PDF 超过 10 MB");
        return pdf;
    }

    private static void DrawSheet(
        XGraphics gfx, IReadOnlyList<LoadedPage> pages, IReadOnlyList<int> selected,
        int sheetIndex, PrintLayout layout, double widthPt, double heightPt)
    {
        var (columns, rows) = PrintLayoutMath.Grid(layout.NUp);
        var cellW = widthPt / columns;
        var cellH = heightPt / rows;
        var onSheet = PrintLayoutMath.PagesOnSheet(selected, sheetIndex, layout.NUp);
        var landscape = PrintLayoutMath.ContentLandscape(layout);
        var nUp = (int)layout.NUp;
        for (var slot = 0; slot < onSheet.Count; slot++)
        {
            var source = pages[onSheet[slot]];
            using var raster = PageRenderer.Raster(source, 150, 1800);
            using var data = SKImage.FromBitmap(raster).Encode(SKEncodedImageFormat.Jpeg, 85)
                ?? throw new DocumentException("无法生成打印页");
            using var image = XImage.FromStream(new MemoryStream(data.ToArray()));
            var col = slot % columns;
            var row = slot / columns;
            DrawFitted(gfx, image, source, col * cellW, row * cellH, cellW, cellH, layout.Fit, landscape, nUp);
        }
    }

    private static void DrawFitted(
        XGraphics gfx, XImage image, LoadedPage page, double x, double y, double cellW, double cellH,
        PrintFitMode fit, bool landscape, int nUp)
    {
        var scale = ContentFit.Scale(page.WidthPt, page.HeightPt, cellW, cellH, fit, landscape, nUp);
        var destW = page.WidthPt * scale;
        var destH = page.HeightPt * scale;
        gfx.Save();
        gfx.IntersectClip(new XRect(x, y, cellW, cellH));
        gfx.TranslateTransform(x + cellW / 2, y + cellH / 2);
        if (landscape)
            gfx.RotateTransform(90);
        gfx.DrawImage(image, -destW / 2, -destH / 2, destW, destH);
        gfx.Restore();
    }

    private static double MmToPt(double mm) => ContentFit.MmToPt(mm);
}
