using System.Text;
using Xunit;

namespace OpenTwainPrint.Core.Tests;

public sealed class IppPaperSizeTests
{
    private static byte[] Response(string[] keywords, bool collections)
    {
        using var stream = new MemoryStream();
        stream.Write([1, 1, 0, 0, 0, 0, 0, 1, 4]);
        void Field(byte tag, string key, byte[] value)
        {
            stream.Write([tag, 0, (byte)key.Length]);
            stream.Write(Encoding.ASCII.GetBytes(key));
            stream.Write([0, (byte)value.Length]);
            stream.Write(value);
        }
        for (var i = 0; i < keywords.Length; i++)
            Field(0x44, i == 0 ? "media-supported" : "", Encoding.ASCII.GetBytes(keywords[i]));
        if (collections)
        {
            Field(0x34, "media-size-supported", []);
            Field(0x4a, "", "x-dimension"u8.ToArray());
            Field(0x21, "", [0, 0, 0x28, 0xed]); // 10477
            Field(0x4a, "", "y-dimension"u8.ToArray());
            Field(0x21, "", [0, 0, 0x5e, 0x42]); // 24130
            Field(0x37, "", []);
            Field(0x34, "", []);
            Field(0x4a, "", "x-dimension"u8.ToArray());
            Field(0x33, "", [0, 0, 0x26, 0x48, 0, 0, 0x7d, 0]);
            Field(0x4a, "", "y-dimension"u8.ToArray());
            Field(0x33, "", [0, 0, 0x26, 0x48, 0, 1, 0xd4, 0xc0]);
            Field(0x37, "", []);
        }
        stream.WriteByte(3);
        return stream.ToArray();
    }

    [Fact]
    public void KeywordsWithoutCollections_PreserveExplicitDimensionsAndIgnoreCustomBoundaries()
    {
        var response = Response(["iso_a4_210x297mm", "na_number-10_4.125x9.5in", "iso_a4_210x297mm",
            "custom_min_98x98mm", "custom_max_320x1200mm", "unknown", "invalid_0x25mm"], false);
        var sizes = IppPaperSizes.Parse(response);
        Assert.NotNull(sizes);
        Assert.Equal("ipp", sizes.Source);
        Assert.Equal(new[] { new PaperSizeInfo("iso_a4_210x297mm", 210, 297),
            new PaperSizeInfo("na_number-10_4.125x9.5in", 104.775, 241.3) }, sizes.Sizes);
        Assert.Empty(sizes.CustomRanges);
        Assert.Null(IppPaperSizes.Parse(response.AsSpan(0, response.Length - 2)));
    }

    [Fact]
    public void Collections_PreserveHundredthsAndKeepDriverDifferencesAndUnmatchedKeywords()
    {
        var response = Response(["iso_a3_297x420mm", "na_number-10_4.125x9.5in"], true);
        var ipp = IppPaperSizes.Parse(response);
        Assert.NotNull(ipp);
        Assert.Equal(2, ipp.Sizes.Length);
        Assert.Contains(new PaperSizeInfo("na_number-10_4.125x9.5in", 104.77, 241.3), ipp.Sizes);
        Assert.Contains(new PaperSizeInfo("iso_a3_297x420mm", 297, 420), ipp.Sizes);
        Assert.Equal(new CustomPaperSizeRange(320, 1200, 98, 98), Assert.Single(ipp.CustomRanges));
        var driver = new PaperSizeCapabilities([new("Envelope #10", 104.7, 241.3)], [], "windowsDeviceCapabilities");
        var combined = WindowsQueuePaperSizes.Combine(driver, ipp);
        Assert.NotNull(combined);
        Assert.Equal("mixed", combined.Source);
        Assert.Equal(new[] { driver, ipp }, combined.Sources);
        Assert.Equal(3, combined.Sizes.Length);
        Assert.Same(driver, WindowsQueuePaperSizes.Combine(driver, null));
        Assert.Same(ipp, WindowsQueuePaperSizes.Combine(null, ipp));
        response[2] = 4;
        Assert.Null(IppPaperSizes.Parse(response));
    }

    [Fact]
    public void Endpoint_UsesOnlyInstalledIppUrisOrWsdDeviceAddresses()
    {
        Assert.Null(QueueIppEndpoint.Resolve("IP_192.168.2.40"));
        Assert.Null(QueueIppEndpoint.Resolve("http://192.168.2.40/print"));
        Assert.Null(QueueIppEndpoint.Resolve("ipp://localhost/ipp/print"));
        Assert.Null(QueueIppEndpoint.Resolve("ipps://user@printer.example/ipp/print"));
        Assert.Null(QueueIppEndpoint.FromWsdLocation("http://127.0.0.1/wsd/mex"));
        Assert.Null(QueueIppEndpoint.FromWsdLocation("http://example.org/wsd/mex"));
        Assert.Equal(new Uri("ipp://192.168.2.40:631/ipp/print"),
            QueueIppEndpoint.FromWsdLocation("http://192.168.2.40:80/wsd/mex"));
        var uri = QueueIppEndpoint.Resolve("ipps://printer.example:631/ipp/print");
        Assert.NotNull(uri);
        var request = IppPaperSizes.GetPrinterAttributes(uri);
        Assert.Equal(new byte[] { 1, 1, 0, 11 }, request[..4]);
        Assert.Contains("media-size-supported", Encoding.ASCII.GetString(request));
        Assert.Equal(3, request[^1]);
    }
}
