using System.Text.Json;
using System.Xml.Linq;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;
using NAPS2.Scan;
using SkiaSharp;
using Xunit;

namespace OpenTwainPrint.Core.Tests;

public sealed class EsclLoopbackTests
{
    [Theory]
    [InlineData("color", "RGB24", "image/jpeg")]
    [InlineData("grayscale", "Grayscale8", "image/jpeg")]
    [InlineData("blackWhite", "BlackAndWhite1", "application/pdf")]
    public async Task WindowsAdapter_RequestsScanFormatAndEncodesLoopbackPage(
        string mode, string expectedColorMode, string expectedFormat)
    {
        if (!OperatingSystem.IsWindows()) return;

        // Exercise the real NAPS2 transport and GDI conversion, without publishing an mDNS service.
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        await using var app = builder.Build();
        const string namespaces = "xmlns:scan=\"http://schemas.hp.com/imaging/escl/2011/05/03\" xmlns:pwg=\"http://www.pwg.org/schemas/2010/12/sm\"";
        const string capabilities = """
            <scan:ScannerCapabilities xmlns:scan="http://schemas.hp.com/imaging/escl/2011/05/03" xmlns:pwg="http://www.pwg.org/schemas/2010/12/sm">
              <pwg:Version>2.0</pwg:Version><pwg:MakeAndModel>Test Scanner</pwg:MakeAndModel>
              <scan:Platen><scan:PlatenInputCaps><scan:MinWidth>1748</scan:MinWidth><scan:MaxWidth>2550</scan:MaxWidth><scan:MaxHeight>3508</scan:MaxHeight></scan:PlatenInputCaps></scan:Platen>
            </scan:ScannerCapabilities>
            """;
        app.MapGet("/eSCL/ScannerCapabilities", () => Results.Text(capabilities, "text/xml"));
        app.MapGet("/eSCL/ScannerStatus", () => Results.Text($"""
            <scan:ScannerStatus {namespaces}><pwg:Version>2.0</pwg:Version><pwg:State>Idle</pwg:State></scan:ScannerStatus>
            """, "text/xml"));
        XDocument? settings = null;
        app.MapPost("/eSCL/ScanJobs", async (HttpRequest request) =>
        {
            settings = await XDocument.LoadAsync(request.Body, LoadOptions.None, request.HttpContext.RequestAborted);
            return Results.Created($"http://{request.Host}/eSCL/ScanJobs/1", (object?)null);
        });
        var original = MockScanImageGenerator.CreateJpeg(1, 1, 150, "color", 90);
        int requests = 0;
        app.MapGet("/eSCL/ScanJobs/1/NextDocument", () => Interlocked.Increment(ref requests) == 1
            ? Results.Bytes(original, "image/jpeg") : Results.NotFound());
        app.MapDelete("/eSCL/ScanJobs/1", () => Results.Ok());
        await app.StartAsync();
        var backend = new Naps2ScannerBackend(NullLogger.Instance);
        var device = new ScanDevice(Driver.Escl, app.Urls.Single() + "/eSCL", "Test Scanner");
        var adapter = new Naps2ScannerAdapter(backend, new DiscoveredScanner(device, new ScanCaps
        {
            FlatbedCaps = new()
            {
                DpiCaps = new() { Values = [150] },
                BitDepthCaps = new() { SupportsColor = true, SupportsGrayscale = true, SupportsBlackAndWhite = true },
            },
        }, EsclPaperSizeReader.Parse(XDocument.Parse(capabilities))));
        var range = Assert.Single(adapter.Capabilities.ScanPaperSizes!.CustomRanges);
        object size = mode == "color" ? new { widthMm = range.MinWidthMm, heightMm = range.MaxHeightMm } : new { name = "A4" };
        var request = JsonSerializer.SerializeToElement(new
        {
            options = new
            {
                paperSource = "flatbed", dpi = 150, colorMode = mode,
                pageSize = size, format = "jpeg", jpegQuality = 73,
            },
        });
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        int pages = 0;
        await foreach (var encoded in adapter.ScanAsync(request, timeout.Token))
        {
            Assert.Equal(0xff, encoded[0]);
            Assert.Equal(0xd8, encoded[1]);
            using var decoded = SKBitmap.Decode(encoded);
            Assert.NotNull(decoded);
            Assert.True(decoded.Height > decoded.Width);
            pages++;
        }
        Assert.NotNull(settings);
        XNamespace scan = "http://schemas.hp.com/imaging/escl/2011/05/03";
        XNamespace pwg = "http://www.pwg.org/schemas/2010/12/sm";
        if (mode == "color")
        {
            Assert.Equal("1748", Assert.Single(settings.Descendants(pwg + "Width")).Value);
            Assert.Equal("3508", Assert.Single(settings.Descendants(pwg + "Height")).Value);
        }
        Assert.Equal(expectedColorMode, Assert.Single(settings.Descendants(scan + "ColorMode")).Value);
        Assert.Equal(expectedFormat, Assert.Single(settings.Descendants(pwg + "DocumentFormat")).Value);
        Assert.All(settings.Descendants(scan + "DocumentFormatExt"), format => Assert.Equal(expectedFormat, format.Value));
        Assert.Equal(1, pages);
        Assert.Equal(2, requests);
    }
}
