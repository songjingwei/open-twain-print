#:package SkiaSharp@3.119.0
#:package SkiaSharp.NativeAssets.Win32@3.119.0
// From the repository root on Windows: dotnet run --file tools/Calibration.cs
// Generates a PDF only. No job is sent to a printer.
using SkiaSharp;

const float pt = 72f / 25.4f;
using var face = SKTypeface.FromFamilyName("Microsoft YaHei");
using var output = new MemoryStream();
using var pdf = SKDocument.CreatePdf(output);
var c = pdf.BeginPage(210 * pt, 297 * pt);
c.Scale(pt);
using var ink = new SKPaint { IsAntialias = true };
var blue = new SKColor(0, 90, 165);
var red = new SKColor(200, 48, 30);
void Label(string text, float x, float y, float size = 3.2f, SKColor? color = null)
{
    using var font = new SKFont(face, size);
    ink.Color = color ?? SKColors.Black;
    ink.Style = SKPaintStyle.Fill;
    // Outline only the glyphs used here so the PDF stays below the Agent upload limit.
    using var path = font.GetTextPath(text, new SKPoint(x - font.MeasureText(text) / 2, y));
    c.DrawPath(path, ink);
}
void Line(float x, float y, float x2, float y2, float width = .2f, SKColor? color = null)
{
    ink.Color = color ?? SKColors.Black;
    ink.Style = SKPaintStyle.Stroke;
    ink.StrokeWidth = width;
    c.DrawLine(x, y, x2, y2, ink);
}
void Target(float x, float y)
{
    Line(x-7, y, x+7, y, .3f);
    Line(x, y-7, x, y+7, .3f);
    ink.Color = red;
    c.DrawCircle(x, y, 4, ink);
}
foreach (var x in new[] { 15, 195 })
    foreach (var y in new[] { 15, 282 }) Target(x, y);
Target(105, 148.5f);
Label("▲  纸张上沿  /  TOP", 105, 14, 3, red);
Label("A4  套印校准页", 105, 30, 7, blue);
Label("OpenTwainPrint     /     210 × 297 mm     /     100%     /     X 0 mm     Y 0 mm", 105, 40);
Label("横向标尺    100 mm", 105, 57, 3.6f, blue);
Line(55, 65, 155, 65);
Line(40, 98.5f, 40, 198.5f);
for (var i = 0; i <= 100; i++)
{
    var length = i % 10 == 0 ? 4 : i % 5 == 0 ? 3 : 1.5f;
    Line(55+i, 65, 55+i, 65+length);
    Line(40, 98.5f+i, 40-length, 98.5f+i);
    if (i % 10 != 0) continue;
    Label($"{i}", 55+i, 74, 2.8f);
    Label($"{i}", 30, 99.5f+i, 2.8f);
}
Label("纵向 100 mm", 36, 91, 3.2f, blue);
Label("纸张中心", 105, 135, 4, blue);
Label("X 105 mm     Y 148.5 mm", 105, 164);
Label("向右为 +X     向下为 +Y", 105, 172);
Line(25, 218, 185, 218, .35f, blue);
Label("用直尺测量十字中心到相邻纸边的距离，目标值均为 15 mm。", 105, 229, 3.6f);
Label("两条标尺应各长 100 mm。若长度不同，请先检查驱动缩放。", 105, 238);
Label("左边距 ______ mm       上边距 ______ mm       右边距 ______ mm       下边距 ______ mm", 105, 253);
Label("请保留此页，记录进纸方向，以便二次套印。", 105, 273, 3.3f, blue);
pdf.EndPage();
pdf.Close();
File.WriteAllBytes("docs/calibration-a4.pdf", output.ToArray());
