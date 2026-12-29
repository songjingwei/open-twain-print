using System.Text.Json;
using SkiaSharp;
using Xunit;

namespace OpenTwainPrint.Core.Tests;

public sealed class PaperSizeTests
{
    [Fact]
    public void StepAlignment_UsesIndependentOriginsAndOnlyFloatingPointTolerance()
    {
        var range = new CustomPaperSizeRange(300, 400, MinWidthMm: 50.05, StepWidthMm: 0.1, StepHeightMm: 0.25);
        Assert.True(range.Contains(new(50.05, 100)));
        Assert.True(range.Contains(new(50.15, 100.25)));
        Assert.True(range.Contains(new(50.05 + 0.1 * 3, 100.5)));
        Assert.False(range.Contains(new(50.1, 100.25)));
        Assert.False(range.Contains(new(50.15, 100.3)));
        Assert.False(range.Contains(new(50.15 + 1e-10, 100.25)));
        Assert.False(range.Contains(new(50.15, 100.25 - 1e-10)));
        Assert.False(range.Contains(new(double.NaN, 100.25)));
        Assert.False(range.Contains(new(50.15, double.PositiveInfinity)));
        Assert.True(new CustomPaperSizeRange(1, 1, StepWidthMm: 0.1, MinHeightMm: 0.03, StepHeightMm: 0.1)
            .Contains(new(0.3, 0.23)));
    }

    [Fact]
    public void Mock_NamedSizesMatchLegacyFieldsAndFitBothBounds()
    {
        var provider = new MockDeviceProvider();
        var scanner = provider.Find(MockDeviceProvider.ScannerId)!;
        var printer = provider.Find(MockDeviceProvider.PrinterId)!;
        Assert.Null(scanner.Capabilities.PrintPaperSizes);
        Assert.Null(printer.Capabilities.ScanPaperSizes);
        Assert.Null(printer.Capabilities.ScanSources);
        var sizes = scanner.Capabilities.ScanPaperSizes!;
        Assert.Equal("mock", sizes.Source);
        Assert.Equal(new[] { "feeder", "duplex" }, scanner.Capabilities.PaperSources);
        Assert.All(scanner.Capabilities.ScanSources!, source => Assert.Equal(sizes, source.PaperSizes));
        Assert.Equal(sizes.Sizes.Select(s => s.Name), scanner.Capabilities.PageSizes);
        Assert.Equal(sizes.Sizes, printer.Capabilities.PrintPaperSizes!.Sizes);
        Assert.Equal(sizes.Sizes.Select(s => new MediaSize(s.WidthMm, s.HeightMm)), printer.Capabilities.PrintOptions!.MediaSizes);
        var range = Assert.Single(sizes.CustomRanges);
        Assert.Equal(new CustomPaperSizeRange(297, 420, 50, 50), range);
        Assert.All(sizes.Sizes, s =>
        {
            Assert.True(range.Contains(new(s.WidthMm, s.HeightMm)));
            scanner.Scanner!.Validate(Scan(new { name = s.Name }));
        });
        foreach (var size in new[] { new MediaSize(50, 50), new(125.5, 175.25), new(297, 420) })
        {
            scanner.Scanner!.Validate(Scan(new { widthMm = size.WidthMm, heightMm = size.HeightMm }));
            var request = JsonSerializer.SerializeToElement(new { options = new
            {
                paperTray = "tray-1", mediaSize = new { widthMm = size.WidthMm, heightMm = size.HeightMm },
                scaling = "fit", offsetMm = new { x = 0, y = 0 }, copies = 1, duplex = false, color = true,
            } });
            printer.Printer!.Validate(request);
            Assert.Equal(size, RequestValidation.GetPrintOptions(request, printer.Capabilities).MediaSize);
        }
    }

    [Theory]
    [InlineData("{\"name\":\"A5\"}", 150, 148, 210)]
    [InlineData("{\"widthMm\":125.5,\"heightMm\":175.25}", 300, 125.5, 175.25)]
    [InlineData("{\"widthMm\":200,\"heightMm\":75}", 150, 200, 75)]
    public async Task MockScan_JpegDimensionsFollowPaperAndDpi(string page, int dpi, double width, double height)
    {
        var scanner = new MockDeviceProvider().Find(MockDeviceProvider.ScannerId)!.Scanner!;
        await using var pages = scanner.ScanAsync(Scan(JsonSerializer.Deserialize<JsonElement>(page), dpi), default).GetAsyncEnumerator();
        Assert.True(await pages.MoveNextAsync());
        using var image = SKBitmap.Decode(pages.Current);
        Assert.Equal((int)Math.Round(width / 25.4 * dpi), image.Width);
        Assert.Equal((int)Math.Round(height / 25.4 * dpi), image.Height);
        Assert.False(await pages.MoveNextAsync());
    }

    [Theory]
    [InlineData("{\"name\":\"A4\",\"widthMm\":210,\"heightMm\":297}")]
    [InlineData("{\"name\":\"A4\",\"heightMm\":297}")]
    [InlineData("{\"widthMm\":210}")]
    [InlineData("{\"widthMm\":1e999,\"heightMm\":100}")]
    [InlineData("{\"widthMm\":-1,\"heightMm\":100}")]
    [InlineData("{\"widthMm\":100,\"heightMm\":0}")]
    [InlineData("{\"widthMm\":\"100\",\"heightMm\":100}")]
    [InlineData("{\"widthMm\":49.99,\"heightMm\":100}", "device.capabilityMismatch")]
    [InlineData("{\"widthMm\":100,\"heightMm\":420.001}", "device.capabilityMismatch")]
    [InlineData("{\"name\":\"A0\"}", "device.capabilityMismatch")]
    public void MockScan_RejectsInvalidAndUnsupportedSizes(string page, string code = "validation.invalidRequest")
    {
        var scanner = new MockDeviceProvider().Find(MockDeviceProvider.ScannerId)!.Scanner!;
        var request = Scan(JsonSerializer.Deserialize<JsonElement>(page));
        Assert.Equal(code, Assert.Throws<JobException>(() => scanner.Validate(request)).Code);
    }

    private static JsonElement Scan(object pageSize, int dpi = 150) => JsonSerializer.SerializeToElement(new
    {
        options = new { dpi, colorMode = "color", paperSource = "feeder", pageSize, format = "jpeg", mockPages = 1 },
    });
}
