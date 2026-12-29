using System.Text;
using Xunit;

namespace OpenTwainPrint.Core.Tests;

public class IppTrayTests
{
    private static readonly Uri Printer = new("ipp://printer.example:631/ipp/print");

    [Fact]
    public void ExplicitAutoReplacesDefaultAndPreservesAllPhysicalSources()
    {
        Assert.Equal(["自动选择", "纸盒1", "纸盒2", "手动送纸"],
            PaperTrays.Normalize(["default", "手动送纸", "自动选择", "Auto", "纸盒1", "纸盒2"]));
        Assert.Equal(["Automatically Select", "Manual Paper Feed"], PaperTrays.Normalize(["Automatically Select", "Manual Paper Feed"]));
    }

    [Fact]
    public void OnlyNumberedSourcesOnCompatiblePrintersAreOffered()
    {
        using var stream = new MemoryStream();
        stream.Write([1,1,0,0,0,0,0,1,4]);
        void Add(byte tag, string name, string value)
        {
            stream.Write([tag,0,(byte)name.Length]);
            stream.Write(Encoding.ASCII.GetBytes(name));
            stream.Write([0,(byte)value.Length]);
            stream.Write(Encoding.ASCII.GetBytes(value));
        }
        Add(0x45, "printer-uuid", "urn:uuid:example");
        Add(0x23, "operations-supported", "\0\0\0\u0002");
        Add(0x23, "", "\0\0\0\u0004");
        Add(0x44, "media-source-supported", "auto");
        foreach (var name in new[]{"tray-1", "tray-2", "tray-1", "by-pass-tray", "tray-3/invalid"}) Add(0x44, "", name);
        Add(0x44, "print-scaling-supported", "none");
        Assert.Null(IppTrays.Parse(Printer, [..stream.ToArray(), 3]));
        Add(0x49, "document-format-supported", "application/pdf");
        Assert.Null(IppTrays.Parse(Printer, stream.ToArray()));
        var result = IppTrays.Parse(Printer, [..stream.ToArray(), 3]);
        Assert.Equal(["tray-1", "tray-2"], result!.Sources);
    }

    [Fact]
    public void ValidationAndSubmissionUseTheSameStrictPaperPath()
    {
        var options = new PrintRequest("ipp:tray-3", new(210,297), "none", (0,0), 2, true, true, "normal", "shortEdge");
        var check = IppTrays.JobPacket(Printer, options, true);
        var job = IppTrays.JobPacket(Printer, options, false);
        Assert.Equal(4, check[3]);
        Assert.Equal(2, job[3]);
        Assert.Equal(check[4..], job[4..]);
        var text = Encoding.ASCII.GetString(job);
        Assert.Contains("media-source", text);
        Assert.Contains("tray-3", text);
        Assert.DoesNotContain("ipp:tray", text);
        Assert.Contains("two-sided-short-edge", text);
        Assert.Contains("ipp-attribute-fidelity", text);
    }
}
