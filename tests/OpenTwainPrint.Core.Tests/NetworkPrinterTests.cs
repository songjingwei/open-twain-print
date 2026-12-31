using Makaretu.Dns;
using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Hosting;
using Xunit;

namespace OpenTwainPrint.Core.Tests;

public class NetworkPrinterTests
{
    [Theory]
    [InlineData("127.0.0.1")]
    [InlineData("169.254.169.254")]
    [InlineData("8.8.8.8")]
    [InlineData("ipp://[::1]/print")]
    [InlineData("http://10.0.0.2:631/")]
    [InlineData("ipp://user@10.0.0.2/ipp/print")]
    [InlineData("ipp://10.0.0.2:80/admin")]
    [InlineData("ipp://10.0.0.2:631/print?x=2")]
    [InlineData("ipp://printer.example:631/ipp/print")]
    public void RejectUnsafeAddresses(string value) => Assert.Null(NetworkPrinterDiscovery.ParseAddress(value));

    [Theory]
    [InlineData("192.168.1.2", "ipp://192.168.1.2:631/ipp/print")]
    [InlineData("ipps://10.0.0.2:443/printers/office", "ipps://10.0.0.2:443/printers/office")]
    [InlineData("ipp://172.16.0.1/ipp/print", "ipp://172.16.0.1:631/ipp/print")]
    public void LocalEndpoints(string address, string expected) => Assert.Equal(expected, NetworkPrinterDiscovery.ParseAddress(address)?.AbsoluteUri);

    [Fact]
    public void BonjourCombinesSplitRecordsAndIgnoresUnrelatedServices()
    {
        const string service = "Office._ipps._tcp.local";
        var records = new NetworkPrinterDiscovery.Announcements();
        var source = IPAddress.Parse("192.168.3.20");
        records.Add(source, [new PTRRecord { Name="_ipps._tcp.local", DomainName=service }]);
        Assert.Single(records.Incomplete());
        records.Add(source, [new SRVRecord { Name=service, Port=631, Target="office.local" },
            new SRVRecord { Name="Other._http._tcp.local", Port=631, Target="other.local" }]);
        records.Add(source, [new TXTRecord { Name=service, Strings = ["rp=printers/office"] }]);
        Assert.Empty(records.Incomplete());
        Assert.Equal("ipps://192.168.3.20:631/printers/office",Assert.Single(records.Endpoints()).AbsoluteUri);
    }

    private static byte[] Response(string uuid = "demo", string format = "application/pdf")
    {
        using var stream = new MemoryStream();
        stream.Write([1,1,0,0,0,0,0,1,4]);
        void Field(byte type, string name, string value)
        {
            var bytes = Encoding.UTF8.GetBytes(value);
            stream.Write([type, 0, (byte)name.Length]);
            stream.Write(Encoding.ASCII.GetBytes(name));
            stream.Write([0, (byte)bytes.Length]);
            stream.Write(bytes);
        }
        Field(0x42, "printer-name", "办公室");
        Field(0x45, "printer-uuid", "urn:uuid:" + uuid);
        Field(0x49, "document-format-supported", format);
        Field(0x23, "operations-supported", "\0\0\0\u0002");
        Field(0x23, "", "\0\0\0\u0004");
        Field(0x44, "media-supported", "iso_a4_210x297mm");
        Field(0x44, "media-source-supported", "tray-1");
        Field(0x44, "", "bad/tray");
        Field(0x44, "sides-supported", "two-sided-long-edge");
        Field(0x44, "print-color-mode-supported", "monochrome");
        Field(0x44, "", "color");
        Field(0x33, "copies-supported", "\0\0\0\u0001\0\0\0\u0005");
        Field(0x23, "printer-state", "\0\0\0\u0003");
        stream.WriteByte(3);
        return stream.ToArray();
    }

    [Fact]
    public void PairOnlyUnambiguousNetworkFunctions()
    {
        var uri = new Uri("ipp://10.0.0.5:631/ipp/print");
        var printer = NetworkPrinterProfile.Parse(uri, Response())!.Device();
        var scanner = new DeviceAdapter("scan-1", "Office", "online", false, printer.Capabilities, null, null)
            { ScannerStatusEndpoint = new Uri("http://10.0.0.5/eSCL/ScannerStatus") };
        var pair = DeviceCatalog.GroupNetworkDevices([scanner, printer]).ToArray();
        Assert.Equal(printer.DeviceId, pair[0].RelatedDeviceId);
        Assert.Equal(scanner.DeviceId, pair[1].RelatedDeviceId);
        Assert.All(DeviceCatalog.GroupNetworkDevices([scanner, printer, scanner with { DeviceId = "other" }]),
            d => Assert.Null(d.RelatedDeviceId));
    }

    [Fact]
    public void CapabilitiesAndFallback()
    {
        var uri = new Uri("ipp://10.0.0.5:631/ipp/print");
        var device = NetworkPrinterProfile.Parse(uri, Response())!.Device();
        Assert.NotNull(device.Printer);
        Assert.Contains("办公室", device.Name);
        Assert.Equal(["auto", "ipp:tray-1"], device.Capabilities.PaperTrays);
        var options = device.Capabilities.PrintOptions!;
        Assert.Equal(new MediaSize(210,297), Assert.Single(options.MediaSizes));
        Assert.Equal(5, options.Copies.Max);
        Assert.Equal([false, true], options.Color);
        Assert.Equal(["longEdge"], options.DuplexEdges!);
        var unsupported = NetworkPrinterProfile.Parse(uri, Response(format: "image/urf"))!.Device();
        Assert.True(unsupported.DiscoveryOnly);
        Assert.Null(unsupported.Printer);
        Assert.Null(NetworkPrinterProfile.Parse(uri, Response()[..^1]));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task DirectPrintValidatesBeforeSendingPdf(bool changed, bool reject)
    {
        await using var app = WebApplication.CreateSlimBuilder().Build();
        app.Urls.Add("http://127.0.0.1:0");
        var calls = new List<byte[]>();
        app.MapPost("/ipp/print", async (HttpContext context) =>
        {
            using var body = new MemoryStream();
            await context.Request.Body.CopyToAsync(body);
            var bytes = body.ToArray();
            calls.Add(bytes);
            context.Response.ContentType = "application/ipp";
            byte[] reply = bytes[3] == 11 ? Response(changed ? "other" : "demo") :
                [1,1,(byte)(reject ? 4 : 0),0,0,0,0,1,3];
            await context.Response.Body.WriteAsync(reply);
        });
        await app.StartAsync();
        var uri = new Uri(app.Urls.Single().Replace("http:","ipp:") + "/ipp/print");
        var device = NetworkPrinterProfile.Parse(uri, Response())!.Device();
        var request = JsonSerializer.SerializeToElement(new { options = new { paperTray="auto", mediaSize=new {widthMm=210,heightMm=297},
            scaling="none", offsetMm=new {x=0,y=0}, copies=1, duplex=false, color=false } });
        var path = Path.GetTempFileName();
        try
        {
            await File.WriteAllTextAsync(path, "%PDF-1.4\n%%EOF");
            Task Print() => device.Printer!.PrintAsync(request, path, _ => Task.CompletedTask, CancellationToken.None);
            if (changed || reject) await Assert.ThrowsAsync<JobException>(Print);
            else await Print();
            Assert.Equal(changed ? new byte[]{11} : reject ? new byte[]{11,4} : new byte[]{11,4,2}, calls.Select(b => b[3]).ToArray());
            if (!changed)
            {
                Assert.Contains("iso_a4_210x297mm", Encoding.ASCII.GetString(calls[1]));
                Assert.DoesNotContain("%PDF", Encoding.ASCII.GetString(calls[1]));
                if (!reject) Assert.Contains("%PDF", Encoding.ASCII.GetString(calls[2]));
            }
        }
        finally { File.Delete(path); await app.StopAsync(); }
    }
}
