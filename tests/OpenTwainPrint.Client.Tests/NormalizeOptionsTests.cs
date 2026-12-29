using OpenTwainPrint.Client;
using Xunit;

namespace OpenTwainPrint.Client.Tests;

public sealed class NormalizeOptionsTests
{
    [Fact]
    public void OptionalControls_AreOmittedByDefaultAndForwardedWhenSet()
    {
        Assert.DoesNotContain("pageLimit", AgentHttp.NormalizeScan(new()).Options.Keys);
        Assert.DoesNotContain("duplexEdge", AgentHttp.NormalizePrint(new()).Options.Keys);
        var scan = AgentHttp.NormalizeScan(new() { PageLimit = 32, Brightness = -100, Contrast = 125,
            AutoCrop = false, AutoDeskew = true, SkipBlankPages = true }).Options;
        Assert.Equal(32, scan["pageLimit"]);
        Assert.Equal(-100, scan["brightness"]);
        Assert.Equal(125, scan["contrast"]);
        Assert.Equal(false, scan["autoCrop"]);
        Assert.Equal(true, scan["autoDeskew"]);
        Assert.Equal(true, scan["skipBlankPages"]);
        Assert.Equal("shortEdge", AgentHttp.NormalizePrint(new() { Duplex = true, DuplexEdge = "shortEdge" }).Options["duplexEdge"]);
    }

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
