using SkiaSharp;

namespace OpenTwainPrint.Core;

// Both layers use millimetres from the top-left of a portrait A4 sheet.
public static class MockWorksheet
{
    public const int MaxPages = 50;
    private const int Rows = 10;
    private const float PointsPerMm = 72f / 25.4f;

    public static byte[] CreateMarksPdf(int pages)
    {
        if (pages is < 1 or > MaxPages)
            throw new JobException(400, "validation.invalidRequest", $"pages must be between 1 and {MaxPages}.");

        using var output = new MemoryStream();
        using var document = SKDocument.CreatePdf(output);
        for (var sequence = 1; sequence <= pages; sequence++)
        {
            var canvas = document.BeginPage(210 * PointsPerMm, 297 * PointsPerMm);
            canvas.Scale(PointsPerMm);
            DrawMarks(canvas, sequence, pages);
            document.EndPage();
        }
        document.Close();
        return output.ToArray();
    }

    private static float Baseline(int row) => 61 + row * 22;
    private static bool Correct(int page, int row) => (page + row) % 4 != 0;

    internal static void DrawSheet(SKCanvas canvas, int page, int pages, int dpi, bool color, string paperLabel)
    {
        using var face = SKTypeface.FromFamilyName("Arial");
        using var heading = new SKFont(face, 8);
        using var body = new SKFont(face, 5.5f);
        using var small = new SKFont(face, 4);
        using var ink = new SKPaint { IsAntialias = true, Color = new SKColor(40, 40, 40) };
        using var accent = new SKPaint { IsAntialias = true, Color = color ? new SKColor(37, 93, 221) : SKColors.DimGray };
        using var rule = new SKPaint { Color = SKColors.LightGray, StrokeWidth = 0.3f };

        canvas.DrawText("Arithmetic practice", 18, 24, SKTextAlign.Left, heading, ink);
        canvas.DrawText($"MOCK   /   PAGE {page} OF {pages}", 18, 34, SKTextAlign.Left, small, accent);
        canvas.DrawLine(18, 41, 192, 41, accent);
        for (var row = 0; row < Rows; row++)
        {
            var y = Baseline(row);
            var a = 10 + (page * 7 + row * 3) % 80;
            var b = 2 + (page + row * 11) % 29;
            var answer = a + b + (Correct(page, row) ? 0 : 1);
            canvas.DrawText($"{row + 1:D2}", 18, y, SKTextAlign.Left, small, accent);
            canvas.DrawText($"{a}  +  {b}  =", 43, y, SKTextAlign.Left, body, ink);
            canvas.DrawText($"{answer}", 108, y, SKTextAlign.Center, body, accent);
            canvas.DrawLine(18, y + 7, 192, y + 7, rule);
        }
        canvas.DrawText($"OpenTwainPrint   /   {paperLabel}   /   {dpi} DPI   /   {(color ? "Color" : "Grayscale")}",
            18, 281, SKTextAlign.Left, small, accent);
    }

    private static void DrawMarks(SKCanvas canvas, int page, int pages)
    {
        using var red = new SKPaint { Color = new SKColor(210, 35, 45), IsAntialias = true,
            StrokeWidth = 0.9f, StrokeCap = SKStrokeCap.Round };
        using var face = SKTypeface.FromFamilyName("Arial");
        using var score = new SKFont(face, 8);
        using var label = new SKFont(face, 4);
        var points = 0;
        for (var row = 0; row < Rows; row++)
        {
            var y = Baseline(row);
            if (Correct(page, row))
            {
                points++;
                canvas.DrawLine(143, y - 2, 146, y + 1, red);
                canvas.DrawLine(146, y + 1, 153, y - 6, red);
            }
            else
            {
                canvas.DrawLine(145, y - 5, 151, y + 1, red);
                canvas.DrawLine(145, y + 1, 151, y - 5, red);
            }
        }
        canvas.DrawText($"{points} / {Rows}", 192, 24, SKTextAlign.Right, score, red);
        canvas.DrawText($"MOCK   /   {page} OF {pages}", 192, 281, SKTextAlign.Right, label, red);
    }
}
