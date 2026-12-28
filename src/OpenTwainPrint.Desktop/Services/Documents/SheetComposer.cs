using SkiaSharp;

namespace OpenTwainPrint.Desktop.Services.Documents;

internal static class SheetComposer
{
    public static byte[] RenderSheet(
        IReadOnlyList<LoadedPage> pages, IReadOnlyList<int> selected,
        int sheetIndex, PrintLayout layout, RasterOptions options)
    {
        var paper = PrintLayoutMath.Physical(layout);
        var dpi = Math.Clamp(options.Dpi <= 0 ? 96 : options.Dpi, 36, 150);
        var width = MmToPx(paper.WidthMm, dpi);
        var height = MmToPx(paper.HeightMm, dpi);
        using var sheet = new SKBitmap(width, height, SKColorType.Bgra8888, SKAlphaType.Opaque);
        using var canvas = new SKCanvas(sheet);
        canvas.Clear(SKColors.White);
        DrawSheet(canvas, pages, selected, sheetIndex, layout, width, height);
        canvas.Flush();
        return ImageCodec.Encode(sheet, options);
    }

    public static void DrawSheet(
        SKCanvas canvas, IReadOnlyList<LoadedPage> pages, IReadOnlyList<int> selected,
        int sheetIndex, PrintLayout layout, int widthPx, int heightPx)
    {
        var (columns, rows) = PrintLayoutMath.Grid(layout.NUp);
        var cellW = widthPx / (float)columns;
        var cellH = heightPx / (float)rows;
        var onSheet = PrintLayoutMath.PagesOnSheet(selected, sheetIndex, layout.NUp);
        var landscape = PrintLayoutMath.ContentLandscape(layout);
        var nUp = (int)layout.NUp;
        var ptToPx = widthPx / ContentFit.MmToPt(PrintLayoutMath.Physical(layout).WidthMm);
        for (var slot = 0; slot < onSheet.Count; slot++)
        {
            var page = pages[onSheet[slot]];
            var col = slot % columns;
            var row = slot / columns;
            using var source = PageRenderer.Raster(page, 110, 1200);
            DrawFitted(canvas, source, page, col * cellW, row * cellH, cellW, cellH, layout.Fit, landscape, nUp, ptToPx);
        }
    }

    private static void DrawFitted(
        SKCanvas canvas, SKBitmap source, LoadedPage page, float x, float y, float cellW, float cellH,
        PrintFitMode fit, bool landscape, int nUp, double ptToPx)
    {
        var scale = ContentFit.Scale(page.WidthPt, page.HeightPt, cellW / ptToPx, cellH / ptToPx, fit, landscape, nUp);
        var destW = (float)(page.WidthPt * scale * ptToPx);
        var destH = (float)(page.HeightPt * scale * ptToPx);
        canvas.Save();
        canvas.ClipRect(new SKRect(x, y, x + cellW, y + cellH));
        canvas.Translate(x + cellW / 2f, y + cellH / 2f);
        if (landscape)
            canvas.RotateDegrees(90);
        canvas.DrawBitmap(source, new SKRect(-destW / 2f, -destH / 2f, destW / 2f, destH / 2f));
        canvas.Restore();
    }

    private static int MmToPx(double mm, int dpi) => Math.Max(1, (int)Math.Round(mm * dpi / 25.4));
}
