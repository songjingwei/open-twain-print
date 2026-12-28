using OpenTwainPrint.Client;
using Xunit;

namespace OpenTwainPrint.Client.Tests;

public sealed class NormalizeOptionsTests
{
    [Fact]
    public void ScanDefaultsMatchTsSdk()
    {
        var (deviceId, options) = AgentHttp.NormalizeScan(new ScanOptions());
        Assert.Equal("mock-01", deviceId);
        Assert.Equal(300, options["dpi"]);
        Assert.Equal("grayscale", options["colorMode"]);
        Assert.Equal("feeder", options["paperSource"]);
        Assert.Equal("jpeg", options["format"]);
        Assert.Equal(85, options["jpegQuality"]);
        Assert.Equal("A4", ((Dictionary<string, string>)options["pageSize"]!)["name"]);
    }

    [Fact]
    public void ScanNamedAndCustomPageSize()
    {
        var named = AgentHttp.NormalizeScan(new ScanOptions { PageSize = "A5" });
        Assert.Equal("A5", ((Dictionary<string, string>)named.Options["pageSize"]!)["name"]);

        var custom = AgentHttp.NormalizeScan(new ScanOptions
        {
            PageSize = new ScanPageSize { WidthMm = 107.25, HeightMm = 298.5 },
        });
        var dims = (Dictionary<string, object?>)custom.Options["pageSize"]!;
        Assert.Equal(107.25, dims["widthMm"]);
        Assert.Equal(298.5, dims["heightMm"]);
    }
}
