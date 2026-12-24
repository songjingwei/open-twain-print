using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;
using NAPS2.Images;
using NAPS2.Scan;
using SkiaSharp;
using Xunit;

namespace OpenTwainPrint.Core.Tests;

public sealed class EsclLoopbackTests
{
    [Fact]
    public async Task WindowsBackend_ReadsAndEncodesPageFromLoopbackScanner()
    {
        if (!OperatingSystem.IsWindows()) return;

        // Exercise the real NAPS2 transport and GDI conversion, without publishing an mDNS service.
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        await using var app = builder.Build();
        const string namespaces = "xmlns:scan=\"http://schemas.hp.com/imaging/escl/2011/05/03\" xmlns:pwg=\"http://www.pwg.org/schemas/2010/12/sm\"";
        app.MapGet("/eSCL/ScannerCapabilities", () => Results.Text($"""
            <scan:ScannerCapabilities {namespaces}>
              <pwg:Version>2.0</pwg:Version><pwg:MakeAndModel>Test Scanner</pwg:MakeAndModel>
              <scan:Platen><scan:PlatenInputCaps><scan:MaxWidth>2550</scan:MaxWidth><scan:MaxHeight>3508</scan:MaxHeight></scan:PlatenInputCaps></scan:Platen>
            </scan:ScannerCapabilities>
            """, "text/xml"));
        app.MapGet("/eSCL/ScannerStatus", () => Results.Text($"""
            <scan:ScannerStatus {namespaces}><pwg:Version>2.0</pwg:Version><pwg:State>Idle</pwg:State></scan:ScannerStatus>
            """, "text/xml"));
        app.MapPost("/eSCL/ScanJobs", (HttpRequest request) =>
            Results.Created($"http://{request.Host}/eSCL/ScanJobs/1", (object?)null));
        var original = MockScanImageGenerator.CreateJpeg(1, 1, 150, "color", 90);
        int requests = 0;
        app.MapGet("/eSCL/ScanJobs/1/NextDocument", () => Interlocked.Increment(ref requests) == 1
            ? Results.Bytes(original, "image/jpeg") : Results.NotFound());
        app.MapDelete("/eSCL/ScanJobs/1", () => Results.Ok());
        await app.StartAsync();
        var backend = new Naps2ScannerBackend(NullLogger.Instance);
        var options = new ScanOptions
        {
            Driver = Driver.Escl, Device = new ScanDevice(Driver.Escl, app.Urls.Single() + "/eSCL", "Test Scanner"),
            PageSize = PageSize.A4, PaperSource = PaperSource.Flatbed, Dpi = 150, BitDepth = BitDepth.Color,
        };
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        int pages = 0;
        await foreach (var page in backend.ScanAsync(options, timeout.Token))
        {
            using (page)
            {
                var encoded = page.EncodeJpeg(85);
                Assert.Equal(0xff, encoded[0]);
                Assert.Equal(0xd8, encoded[1]);
                using var decoded = SKBitmap.Decode(encoded);
                Assert.NotNull(decoded);
                Assert.True(decoded.Height > decoded.Width);
                pages++;
            }
        }
        Assert.Equal(1, pages);
        Assert.Equal(2, requests);
    }
}
