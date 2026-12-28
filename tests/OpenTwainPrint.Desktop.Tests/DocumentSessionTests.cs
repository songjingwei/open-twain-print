using OpenTwainPrint.Desktop.Services.Documents;
using Xunit;

namespace OpenTwainPrint.Desktop.Tests;

public sealed class DocumentSessionTests
{
    [Fact]
    public async Task Load_OrdersFiles_AndRejectsBadInput()
    {
        var dir = Dir();
        var pdf = Path.Combine(dir, "a.pdf");
        var png = Path.Combine(dir, "b.png");
        await File.WriteAllBytesAsync(pdf, DocumentFixtures.PdfA4(2));
        await File.WriteAllBytesAsync(png, DocumentFixtures.Png());
        await using var session = DocumentSessionFactory.Create();
        await session.LoadAsync([pdf, png]);
        Assert.Equal(3, session.PageCount);
        Assert.Equal(["a.pdf", "a.pdf", "b.png"], session.Pages.Select(p => p.FileName).ToArray());
        await Assert.ThrowsAsync<DocumentException>(() => session.AddAsync([Path.Combine(dir, "missing.pdf")]));
        var txt = Path.Combine(dir, "note.txt");
        await File.WriteAllTextAsync(txt, "nope");
        await Assert.ThrowsAsync<DocumentException>(() => session.LoadAsync([txt]));
    }

    [Fact]
    public async Task Preview_AndPassthrough_StayUnderAgentLimits()
    {
        var dir = Dir();
        var pdf = Path.Combine(dir, "a4.pdf");
        await File.WriteAllBytesAsync(pdf, DocumentFixtures.PdfA4(2));
        await using var session = DocumentSessionFactory.Create();
        await session.LoadAsync([pdf]);
        var preview = await session.RenderPageAsync(0, new RasterOptions { MaxEdgePx = 240, Format = RasterFormat.Png });
        Assert.True(preview.Length > 8 && preview[0] == 0x89);
        var layout = new PrintLayout { Paper = PaperMm.A4 };
        var result = await session.ComposePrintPdfAsync(layout);
        Assert.True(result.Passthrough);
        Assert.Equal(2, result.PageCount);
        Assert.Equal(210, result.PhysicalPaper.WidthMm);
        Assert.Equal(297, result.PhysicalPaper.HeightMm);
        Assert.True(result.Pdf.Length <= DocumentLimits.MaxFileBytes);
    }

    private static string Dir() => Directory.CreateTempSubdirectory("otp-doc").FullName;
}
