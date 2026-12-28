using OpenTwainPrint.Desktop.Services.Documents;
using Xunit;

namespace OpenTwainPrint.Desktop.Tests;

public sealed class PageRangeTests
{
    [Fact]
    public void Resolve_ParsesCommaAndDash_AndCurrentPage()
    {
        Assert.Equal([0, 2, 3, 4], PageRanges.Resolve(6, "1,3-5", null));
        Assert.Equal([1], PageRanges.Resolve(6, "1,3-5", 2));
        Assert.Equal([0, 1, 2], PageRanges.Resolve(3, null, null));
    }

    [Fact]
    public void Resolve_RejectsOutOfRange()
    {
        Assert.Throws<DocumentException>(() => PageRanges.Resolve(3, "1-9", null));
        Assert.Throws<DocumentException>(() => PageRanges.Resolve(3, null, 4));
        Assert.Throws<DocumentException>(() => PageRanges.Resolve(0, null, null));
    }
}
