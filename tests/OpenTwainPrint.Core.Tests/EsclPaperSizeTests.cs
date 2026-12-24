using System.Text.Json;
using System.Xml.Linq;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;
using NAPS2.Images;
using NAPS2.Scan;
using Xunit;

namespace OpenTwainPrint.Core.Tests;

public sealed class EsclPaperSizeTests
{
    private const string Xml = """
        <ScannerCapabilities xmlns="http://schemas.hp.com/imaging/escl/2011/05/03">
          <Platen><PlatenInputCaps>
            <MinWidth>1748</MinWidth><MinHeight>1748</MinHeight>
            <MaxWidth>3508</MaxWidth><MaxHeight>5100</MaxHeight>
          </PlatenInputCaps></Platen>
          <Adf>
            <AdfSimplexInputCaps><MinWidth>600</MinWidth><MinHeight>900</MinHeight>
              <MaxWidth>2550</MaxWidth><MaxHeight>3300</MaxHeight></AdfSimplexInputCaps>
            <AdfDuplexInputCaps><MinWidth>1800</MinWidth><MinHeight>2400</MinHeight>
              <MaxWidth>2400</MaxWidth><MaxHeight>3000</MaxHeight></AdfDuplexInputCaps>
          </Adf>
          <BrightnessSupport><Step>1</Step></BrightnessSupport>
        </ScannerCapabilities>
        """;

    [Fact]
    public void Limits_FilterNamedSizesAndValidateExactCustomBoundsPerSource()
    {
        var ranges = EsclPaperSizeReader.Parse(XDocument.Parse(Xml));
        var adapter = Adapter(ranges);
        var sources = adapter.Capabilities.ScanSources!;
        Assert.Equal("esclScannerCapabilities", adapter.Capabilities.ScanPaperSizes!.Source);
        var flatbed = Assert.Single(sources[0].PaperSizes!.CustomRanges);
        Assert.Equal(147.99733333333333, flatbed.MinWidthMm!.Value, 10);
        Assert.Equal(flatbed.MinWidthMm, flatbed.MinHeightMm);
        Assert.Equal(297.0106666666667, flatbed.MaxWidthMm, 10);
        Assert.Equal(431.8, flatbed.MaxHeightMm);
        Assert.Null(flatbed.StepWidthMm);
        Assert.Null(flatbed.StepHeightMm);
        Assert.Contains("A5", sources[0].PageSizes!);
        Assert.Contains("A3", sources[0].PageSizes!);
        Assert.DoesNotContain("A6", sources[0].PageSizes!);
        Assert.DoesNotContain("Statement", sources[0].PageSizes!);
        Assert.Equal(new CustomPaperSizeRange(215.9, 279.4, 50.8, 76.2), Assert.Single(sources[1].PaperSizes!.CustomRanges));
        Assert.Equal(new CustomPaperSizeRange(203.2, 254, 152.4, 203.2), Assert.Single(sources[2].PaperSizes!.CustomRanges));
        adapter.Validate(Request("feeder", new { name = "A6" }));
        adapter.Validate(Request("flatbed", new { name = "A5" }));
        adapter.Validate(Request("flatbed", new { widthMm = flatbed.MinWidthMm, heightMm = flatbed.MinHeightMm }));
        adapter.Validate(Request("flatbed", new { widthMm = flatbed.MaxWidthMm, heightMm = flatbed.MaxHeightMm }));
        adapter.Validate(Request("duplex", new { widthMm = 152.4, heightMm = 203.2 }));
        foreach (var request in new[]
        {
            Request("flatbed", new { name = "A6" }), Request("duplex", new { name = "A5" }),
            Request("flatbed", new { widthMm = 147.997, heightMm = 210 }),
            Request("flatbed", new { widthMm = 210, heightMm = 147.997 }),
            Request("flatbed", new { widthMm = 297.011, heightMm = 420 }),
            Request("flatbed", new { widthMm = 297, heightMm = 431.801 }),
            Request("duplex", new { widthMm = 152.399, heightMm = 203.2 }),
        }) Assert.Equal("device.capabilityMismatch", Assert.Throws<JobException>(() => adapter.Validate(request)).Code);
    }

    [Fact]
    public void InvalidSource_FallsBackIndependentlyAndMissingMinimumRemainsUnknown()
    {
        var ranges = EsclPaperSizeReader.Parse(XDocument.Parse(Xml.Replace("<MinWidth>1748</MinWidth>", "")
            .Replace("<MaxHeight>3300</MaxHeight>", "<MaxHeight>1</MaxHeight>")
            .Replace("<MinHeight>2400</MinHeight>", "<MinHeight>bad</MinHeight>")));
        Assert.Null(Assert.Single(ranges).Value.MinWidthMm);
        var adapter = Adapter(ranges);
        Assert.Equal("mixed", adapter.Capabilities.ScanPaperSizes!.Source);
        Assert.Equal("naps2ScanArea", adapter.Capabilities.ScanSources![1].PaperSizes!.Source);
        Assert.Equal("naps2ScanArea", adapter.Capabilities.ScanSources![2].PaperSizes!.Source);
    }

    [Fact]
    public async Task Discovery_ReadsOnlyConnectionUriAndCachesBoundedNonRedirectingGet()
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        await using var app = builder.Build();
        var requests = 0;
        app.MapGet("/device/eSCL/ScannerCapabilities", () =>
        {
            Interlocked.Increment(ref requests);
            return Results.Text(Xml, "text/xml");
        });
        app.MapGet("/redirect/ScannerCapabilities", () => Results.Redirect("/device/eSCL/ScannerCapabilities"));
        app.MapGet("/huge/ScannerCapabilities", () => Results.Text(Xml + new string(' ', 530000)));
        app.MapGet("/bad/ScannerCapabilities", () => Results.Text("<!DOCTYPE a>" + Xml));
        app.MapGet("/slow/ScannerCapabilities", async (CancellationToken token) =>
        {
            await Task.Delay(TimeSpan.FromSeconds(3), token);
            return Results.Text(Xml);
        });
        await app.StartAsync();
        var root = app.Urls.Single();
        var reader = new EsclPaperSizeReader();
        var url = root + "/device/eSCL/";
        ScanDevice Device(string? uri, Driver driver = Driver.Escl) => new(driver, url, "Scanner", null, uri);
        foreach (var device in new[] { Device(null), Device(url, Driver.Wia), Device(url + "?url=test"), Device("file:///eSCL") })
            Assert.Empty(await reader.ReadAsync(device, default));
        foreach (var path in new[] { "redirect", "huge", "bad", "slow" })
            Assert.Empty(await reader.ReadAsync(Device(root + "/" + path), default));
        Assert.Equal(0, requests);
        var results = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => reader.ReadAsync(Device(url), default)));
        Assert.All(results, result => Assert.Equal(3, result.Count));
        Assert.Equal(3, (await reader.ReadAsync(Device(url), default)).Count);
        Assert.Equal(1, requests);
    }

    private static Naps2ScannerAdapter Adapter(Dictionary<PaperSource, CustomPaperSizeRange> ranges)
    {
        var caps = new PerSourceCaps
        {
            DpiCaps = new() { Values = [150] }, BitDepthCaps = new() { SupportsColor = true },
            PageSizeCaps = new() { ScanArea = PageSize.A3 },
        };
        return new Naps2ScannerAdapter(new Naps2ScannerBackend(NullLogger.Instance),
            new DiscoveredScanner(new ScanDevice(Driver.Escl, "id", "Scanner"),
                new ScanCaps { FlatbedCaps = caps, FeederCaps = caps, DuplexCaps = caps }, ranges));
    }

    private static JsonElement Request(string paperSource, object pageSize) => JsonSerializer.SerializeToElement(new
    {
        options = new { dpi = 150, colorMode = "color", paperSource, pageSize, format = "jpeg" },
    });
}
