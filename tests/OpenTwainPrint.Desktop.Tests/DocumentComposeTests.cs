using OpenTwainPrint.Desktop.Services.Documents;
using Xunit;

namespace OpenTwainPrint.Desktop.Tests;

public sealed class DocumentComposeTests
{
    [Fact]
    public async Task LandscapeNUp_WritesPortraitPhysicalPages()
    {
        var dir = Directory.CreateTempSubdirectory("otp-nup").FullName;
        var png = Path.Combine(dir, "p.png");
        await File.WriteAllBytesAsync(png, DocumentFixtures.Png(80, 40));
        await using var session = DocumentSessionFactory.Create();
        await session.LoadAsync([png, png, png, png]);
        var layout = new PrintLayout
        {
            Paper = PaperMm.A4,
            Orientation = PageOrientation.Landscape,
            NUp = NUp.Four,
            Fit = PrintFitMode.Fit,
        };
        Assert.Equal(1, session.SheetCount(layout));
        var sheet = await session.RenderSheetAsync(0, layout, new RasterOptions { MaxEdgePx = 400 });
        Assert.True(sheet.Length > 8);
        var result = await session.ComposePrintPdfAsync(layout);
        Assert.False(result.Passthrough);
        Assert.Equal(1, result.PageCount);
        Assert.Equal(210, result.PhysicalPaper.WidthMm);
        Assert.Equal(297, result.PhysicalPaper.HeightMm);
        var sizes = PdfDocumentReader.ReadSizes(result.Pdf);
        Assert.Single(sizes);
        Assert.InRange(sizes[0].Width * 25.4 / 72.0, 209.5, 210.5);
        Assert.InRange(sizes[0].Height * 25.4 / 72.0, 296.5, 297.5);
    }

    [Fact]
    public async Task ActualSize_UsesSourcePoints_AndAllowsPassthrough()
    {
        Assert.Equal(1.0, ContentFit.Scale(595.276, 841.89, 595.276, 841.89, PrintFitMode.ActualSize, false, 1), 3);
        Assert.InRange(ContentFit.Scale(595.276, 841.89, 297.638, 420.945, PrintFitMode.ActualSize, false, 4), 0.49, 0.51);
        var dir = Directory.CreateTempSubdirectory("otp-actual").FullName;
        var pdf = Path.Combine(dir, "a4.pdf");
        await File.WriteAllBytesAsync(pdf, DocumentFixtures.PdfA4(1));
        await using var session = DocumentSessionFactory.Create();
        await session.LoadAsync([pdf]);
        var layout = new PrintLayout { Paper = PaperMm.A4, Fit = PrintFitMode.ActualSize };
        var result = await session.ComposePrintPdfAsync(layout);
        Assert.True(result.Passthrough);
        Assert.Equal(210, result.PhysicalPaper.WidthMm);
    }

    [Fact]
    public async Task MergeImages_UsesSameEngine()
    {
        await using var session = DocumentSessionFactory.Create();
        var pdf = await session.MergeImagesToPdfAsync(
            [DocumentFixtures.Jpeg(), DocumentFixtures.Png()], PaperMm.A5);
        var sizes = PdfDocumentReader.ReadSizes(pdf);
        Assert.Equal(2, sizes.Length);
        Assert.InRange(sizes[0].Width * 25.4 / 72.0, 147.5, 148.5);
        var rotated = ImageTools.Rotate(DocumentFixtures.Png(20, 10), 90);
        var (w, h) = ImageCodec.Size(rotated);
        Assert.Equal(10, w);
        Assert.Equal(20, h);
    }
}
