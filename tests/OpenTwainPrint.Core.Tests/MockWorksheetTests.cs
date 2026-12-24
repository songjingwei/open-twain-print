using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using SkiaSharp;
using Xunit;

namespace OpenTwainPrint.Core.Tests;

public sealed class MockWorksheetTests
{
    [Fact]
    public void Discover_ExposesOnlySupportedFunctions()
    {
        var provider = new MockDeviceProvider();
        var devices = provider.Discover();
        Assert.All(devices, device => Assert.Same(device, provider.Find(device.DeviceId)));
        Assert.Equal("mock-01", devices[0].DeviceId);
        var scanner = Assert.Single(devices, d => d.Scanner != null && d.Printer == null);
        Assert.Empty(scanner.Capabilities.PaperTrays);
        Assert.Null(scanner.Capabilities.MockPrintScenarios);
        Assert.Null(scanner.Capabilities.PrintOptions);
        Assert.Equal(new CapabilityRange(1, 100), scanner.Capabilities.JpegQualityRange);
        var printer = Assert.Single(devices, d => d.Printer != null && d.Scanner == null);
        Assert.Empty(printer.Capabilities.Formats);
        Assert.Null(printer.Capabilities.MockScanScenarios);
        Assert.Null(printer.Capabilities.JpegQualityRange);
        Assert.NotNull(printer.Capabilities.PrintOptions);
    }

    [Fact]
    public async Task Adf_YieldsDistinctPortraitA4Jpegs()
    {
        var scanner = new MockDeviceProvider().Find(MockDeviceProvider.ScannerId)!.Scanner!;
        var request = JsonSerializer.SerializeToElement(new
        {
            deviceId = MockDeviceProvider.ScannerId,
            options = new { dpi = 150, colorMode = "color", paperSource = "feeder",
                pageSize = new { name = "A4" }, format = "jpeg", mockPages = 2 },
        });
        var pages = new List<byte[]>();
        await foreach (var bytes in scanner.ScanAsync(request, CancellationToken.None))
        {
            using var image = SKBitmap.Decode(bytes);
            Assert.Equal((1240, 1754), (image.Width, image.Height));
            pages.Add(bytes);
        }
        Assert.Equal(2, pages.Count);
        Assert.NotEqual(pages[0], pages[1]);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    [InlineData(50)]
    public void MarksPdf_MatchesRequestedSheetCount(int pages)
    {
        var pdf = Encoding.Latin1.GetString(MockWorksheet.CreateMarksPdf(pages));
        Assert.StartsWith("%PDF-", pdf);
        Assert.Equal(pages, Regex.Count(pdf, @"/Type\s*/Page\b"));
        Assert.EndsWith("%%EOF", pdf.TrimEnd());
    }

    [Theory]
    [InlineData(0)]
    [InlineData(51)]
    public void MarksPdf_RejectsInvalidPageCount(int pages)
    {
        var ex = Assert.Throws<JobException>(() => MockWorksheet.CreateMarksPdf(pages));
        Assert.Equal(400, ex.StatusCode);
    }
}
