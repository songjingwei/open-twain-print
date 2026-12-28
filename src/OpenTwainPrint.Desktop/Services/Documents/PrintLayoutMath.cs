namespace OpenTwainPrint.Desktop.Services.Documents;

internal static class PrintLayoutMath
{
    public static (int Columns, int Rows) Grid(NUp nUp) => nUp switch
    {
        NUp.One => (1, 1),
        NUp.Two => (1, 2),
        NUp.Four => (2, 2),
        NUp.Six => (2, 3),
        NUp.Nine => (3, 3),
        _ => throw new DocumentException("不支持的每页张数"),
    };

    public static PaperMm Physical(PrintLayout layout) => layout.Paper.Portrait();

    public static bool ContentLandscape(PrintLayout layout) => layout.Orientation == PageOrientation.Landscape;

    public static int SheetCount(int selectedPages, NUp nUp)
    {
        var per = (int)nUp;
        if (selectedPages <= 0 || per <= 0)
            return 0;
        return (selectedPages + per - 1) / per;
    }

    public static IReadOnlyList<int> PagesOnSheet(IReadOnlyList<int> selected, int sheetIndex, NUp nUp)
    {
        var per = (int)nUp;
        var start = sheetIndex * per;
        if (sheetIndex < 0 || start >= selected.Count)
            throw new DocumentException("预览页超出范围");
        var count = Math.Min(per, selected.Count - start);
        return selected.Skip(start).Take(count).ToArray();
    }
}
