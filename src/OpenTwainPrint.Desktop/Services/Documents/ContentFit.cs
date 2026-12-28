namespace OpenTwainPrint.Desktop.Services.Documents;

internal static class ContentFit
{
    public static double MmToPt(double mm) => mm * 72.0 / 25.4;

    public static double Scale(
        double sourceWidthPt, double sourceHeightPt,
        double cellW, double cellH,
        PrintFitMode fit, bool landscape, int nUp)
    {
        if (sourceWidthPt <= 0 || sourceHeightPt <= 0 || cellW <= 0 || cellH <= 0)
            throw new DocumentException("页面尺寸无效");
        var boxW = landscape ? cellH : cellW;
        var boxH = landscape ? cellW : cellH;
        var fitScale = Math.Min(boxW / sourceWidthPt, boxH / sourceHeightPt);
        if (fit == PrintFitMode.Fit || nUp > 1)
            return fitScale;
        return 1.0;
    }

    public static bool MatchesPaper(LoadedPage page, PaperMm paper, double toleranceMm = 0.5)
    {
        var widthMm = page.WidthPt * 25.4 / 72.0;
        var heightMm = page.HeightPt * 25.4 / 72.0;
        return Math.Abs(widthMm - paper.WidthMm) <= toleranceMm &&
               Math.Abs(heightMm - paper.HeightMm) <= toleranceMm;
    }
}
