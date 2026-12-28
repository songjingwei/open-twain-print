using OpenTwainPrint.Desktop.Services;
using Xunit;

namespace OpenTwainPrint.Desktop.Tests;

public sealed class PdfSelectionTests
{
    [Fact]
    public void InvalidBytes_ClearPreviousSelection()
    {
        var bad = PdfSelection.Accept("note.txt", "not a pdf"u8.ToArray());
        Assert.False(bad.Ok);
        Assert.Null(bad.Bytes);
        Assert.Equal(PdfSelection.EmptyLabel, bad.FileLabel);
        Assert.Contains("不是有效的 PDF", bad.Error);
    }

    [Fact]
    public void Oversized_Rejected()
    {
        var bytes = new byte[PdfSelection.MaxBytes + 1];
        Buffer.BlockCopy("%PDF-"u8.ToArray(), 0, bytes, 0, 5);
        var pick = PdfSelection.Accept("big.pdf", bytes);
        Assert.False(pick.Ok);
        Assert.Contains("10 MB", pick.Error);
    }

    [Fact]
    public void TruncatedPdf_Rejected()
    {
        var pick = PdfSelection.Accept("truncated.pdf", "%PDF-1.4\n"u8.ToArray());
        Assert.False(pick.Ok);
    }

    [Fact]
    public void PdfHeaderAndEndMarker_Accepted()
    {
        var bytes = "%PDF-1.4\nstartxref\n0\n%%EOF\n"u8.ToArray();
        var pick = PdfSelection.Accept("doc.pdf", bytes);
        Assert.True(pick.Ok);
        Assert.Equal(bytes, pick.Bytes);
        Assert.Contains("doc.pdf", pick.FileLabel);
    }
}
