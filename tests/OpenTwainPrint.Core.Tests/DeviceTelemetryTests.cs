using System.Buffers.Binary;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;
using Xunit;

namespace OpenTwainPrint.Core.Tests;

public sealed class DeviceTelemetryTests
{
    [Fact]
    public void Ipp_CanonIdleMediaEmptyReport_IsOnlineAndDropsVirtualAuto()
    {
        var packet = CanonIdle();
        var snapshot = IppPrinterTelemetry.Parse(packet, ["ipp:tray-1", "ipp:tray-2", "ipp:tray-3", "ipp:tray-4", "byPassTray"]);
        Assert.NotNull(snapshot);
        Assert.Equal("online", snapshot.Status);
        Assert.True(snapshot.Telemetry.Live);
        Assert.Equal(DeviceTelemetrySources.Ipp, snapshot.Telemetry.Source);
        Assert.Equal(["media-empty-report"], snapshot.Telemetry.Reasons);
        Assert.True(snapshot.Telemetry.AcceptingJobs);
        Assert.Equal(0, snapshot.Telemetry.QueueDepth);
        Assert.Null(snapshot.Telemetry.FeederHasPaper);
        Assert.DoesNotContain(snapshot.Telemetry.Trays, t => t.Id.Contains("auto", StringComparison.OrdinalIgnoreCase) ||
            t.Name.Equals("auto", StringComparison.OrdinalIgnoreCase));
        Assert.Equal(["ipp:tray-1", "ipp:tray-2", "ipp:tray-3", "ipp:tray-4", "byPassTray"],
            snapshot.Telemetry.Trays.Select(t => t.Id));
        Assert.All(snapshot.Telemetry.Trays.Take(4), t =>
        {
            Assert.False(t.HasPaper);
            Assert.Equal(0, t.Level);
            Assert.Equal(550, t.Capacity);
        });
        var bypass = snapshot.Telemetry.Trays[^1];
        Assert.True(bypass.HasPaper);
        Assert.Null(bypass.Level);
        Assert.Equal(100, bypass.Capacity);
        Assert.Equal(["Black Toner", "Cyan Toner"], snapshot.Telemetry.Supplies.Select(s => s.Name));
        Assert.Equal(new int?[] { 80, 10 }, snapshot.Telemetry.Supplies.Select(s => s.Percent));
    }

    [Fact]
    public void Ipp_LevelSentinelsAndStatusBits_DoNotInventPaperCounts()
    {
        Assert.Equal<(bool?, int?, int?)>((null, null, 550), IppPrinterTelemetry.DecodeLevel(-2, 550));
        Assert.Equal<(bool?, int?, int?)>((true, null, 550), IppPrinterTelemetry.DecodeLevel(-3, 550));
        Assert.Equal<(bool?, int?, int?)>((null, null, 550), IppPrinterTelemetry.DecodeLevel(null, 550));
        Assert.Equal("paused", IppPrinterTelemetry.MapStatus(IppPrinterTelemetry.Stopped, [DeviceTelemetryReasons.Paused]));
        Assert.Equal("online", IppPrinterTelemetry.MapStatus(IppPrinterTelemetry.Idle, []));
        Assert.Equal("online", IppPrinterTelemetry.MapStatus(IppPrinterTelemetry.Idle, ["connecting-to-device"]));
    }

    [Fact]
    public void Ipp_DoesNotMixMarkerAndPrinterSupplyOrAssumePercents()
    {
        var mixed = Packet(fields =>
        {
            fields.Integer("printer-state", 3);
            fields.Boolean("printer-is-accepting-jobs", false);
            fields.Text("printer-state-reasons", "none");
            fields.Text("marker-names", "Black", 0x41);
            fields.Integer("marker-levels", 40);
            fields.Octet("printer-supply", "type=toner;colorantName=Cyan;level=12;maxcapacity=100;");
            fields.Octet("printer-supply", "type=toner;colorantName=Magenta;level=7;");
        });
        var snapshot = IppPrinterTelemetry.Parse(mixed);
        Assert.NotNull(snapshot);
        Assert.Equal("online", snapshot.Status);
        Assert.False(snapshot.Telemetry.AcceptingJobs);
        Assert.Equal(["Black"], snapshot.Telemetry.Supplies.Select(s => s.Name));
        Assert.Equal(40, snapshot.Telemetry.Supplies[0].Percent);

        var suppliesOnly = Packet(fields =>
        {
            fields.Integer("printer-state", 5);
            fields.Text("printer-state-reasons", "paused");
            fields.Boolean("printer-is-accepting-jobs", false);
            fields.Octet("printer-supply", "type=toner;colorantName=Cyan;level=12;maxcapacity=100;");
            fields.Octet("printer-supply", "type=toner;colorantName=Magenta;level=7;");
            fields.Octet("printer-supply", "type=wasteToner;colorantName=Waste;level=80;maxcapacity=100;");
        });
        var paused = IppPrinterTelemetry.Parse(suppliesOnly)!;
        Assert.Equal("paused", paused.Status);
        Assert.False(paused.Telemetry.AcceptingJobs);
        Assert.Equal(2, paused.Telemetry.Supplies.Length);
        Assert.Equal("Cyan", paused.Telemetry.Supplies[0].Name);
        Assert.Equal(12, paused.Telemetry.Supplies[0].Percent);
        Assert.Equal("Magenta", paused.Telemetry.Supplies[1].Name);
        Assert.Null(paused.Telemetry.Supplies[1].Percent);
    }

    [Fact]
    public void Escl_UsesTopLevelStateAndIgnoresJobHistory()
    {
        var xml = XDocument.Parse("""
            <scan:ScannerStatus xmlns:scan="http://schemas.hp.com/imaging/escl/2011/05/03" xmlns:pwg="http://www.pwg.org/schemas/2010/12/sm">
              <pwg:Version>2.0</pwg:Version>
              <pwg:State>Idle</pwg:State>
              <scan:AdfState>ScannerAdfEmpty</scan:AdfState>
              <scan:Jobs><scan:JobInfo><pwg:JobState>Aborted</pwg:JobState></scan:JobInfo></scan:Jobs>
            </scan:ScannerStatus>
            """);
        var snapshot = EsclScannerTelemetry.Parse(xml);
        Assert.NotNull(snapshot);
        Assert.Equal("online", snapshot.Status);
        Assert.False(snapshot.Telemetry.FeederHasPaper);
        Assert.Equal([DeviceTelemetryReasons.ScannerAdfEmpty], snapshot.Telemetry.Reasons);
        Assert.Null(EsclScannerTelemetry.StatusEndpoint("http://user@127.0.0.1/eSCL"));
    }

    [Fact]
    public void Escl_ReportsJamWithUnknownFeederQuantity()
    {
        var snapshot = EsclScannerTelemetry.Parse(XDocument.Parse("""
            <scan:ScannerStatus xmlns:scan="http://schemas.hp.com/imaging/escl/2011/05/03" xmlns:pwg="http://www.pwg.org/schemas/2010/12/sm">
              <pwg:State>Stopped</pwg:State><scan:AdfState>ScannerAdfJam</scan:AdfState>
            </scan:ScannerStatus>
            """));
        Assert.NotNull(snapshot);
        Assert.Equal("error", snapshot.Status);
        Assert.Contains("media-jam", snapshot.Telemetry.Reasons);
        Assert.Null(snapshot.Telemetry.FeederHasPaper);
    }

    [Fact]
    public void InvalidResponsesAndAddressFieldsAreIgnored()
    {
        var packet = Packet(fields =>
        {
            fields.Integer("printer-state", 3);
            fields.Text("printer-state-reasons", "http://192.168.1.20/print");
            fields.Octet("printer-input-tray", "name=192.168.1.20;level=3;");
            fields.Octet("printer-supply", "type=toner;colorantName=http://printer.local/;level=5;maxcapacity=10;");
        });
        Assert.Null(IppPrinterTelemetry.Parse(packet.AsSpan(0, packet.Length - 1)));
        Assert.Null(IppPrinterTelemetry.Parse(Packet(_ => { })));
        var live = IppPrinterTelemetry.Parse(packet)!;
        Assert.Empty(live.Telemetry.Reasons);
        Assert.Empty(live.Telemetry.Trays);
        Assert.Equal("toner", Assert.Single(live.Telemetry.Supplies).Name);
    }

    [Fact]
    public void MixedQueueTelemetry_PrefersDeviceDepthAndExposesLocalDepth()
    {
        var spooler = WindowsSpoolerTelemetry.Read(WindowsSpoolerTelemetry.Paused, 0, 3);
        var ipp = IppPrinterTelemetry.Parse(CanonIdle());
        var combined = DeviceTelemetryQuery.Combine(spooler, ipp)!;
        Assert.Equal("paused", combined.Status);
        Assert.Equal("windows-spooler+ipp", combined.Telemetry.Source);
        Assert.Equal(0, combined.Telemetry.QueueDepth);
        Assert.Equal(3, combined.Telemetry.LocalQueueDepth);
        Assert.Equal(["paused", "media-empty-report"], combined.Telemetry.Reasons);
    }

    [Fact]
    public async Task TimeoutFallsBackAndClientCancellationDoesNotCancelTheSharedRead()
    {
        var device = WindowsPrintQueueProvider.MapQueue("Test", null, null, 0, 0);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int calls = 0;
        var query = new DeviceTelemetryQuery(async (_, _) =>
        {
            Interlocked.Increment(ref calls);
            started.TrySetResult();
            await release.Task;
            return null;
        }, TimeSpan.FromMilliseconds(300));
        try
        {
            var pending = query.QueryAsync(device);
            await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
            using var stop = new CancellationTokenSource();
            var cancelled = query.QueryAsync(device, stop.Token);
            stop.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => cancelled);
            Assert.False((await pending).Telemetry.Live);
            Assert.False((await query.QueryAsync(device)).Telemetry.Live);
            Assert.Equal(1, Volatile.Read(ref calls));
        }
        finally { release.TrySetResult(); }
    }

    [Fact]
    public void Spooler_MapsMultipleReasonsAndQueueDepth()
    {
        var live = WindowsSpoolerTelemetry.Read(
            WindowsSpoolerTelemetry.PaperJam | WindowsSpoolerTelemetry.DoorOpen | WindowsSpoolerTelemetry.Paused, 0, 3);
        Assert.Equal("error", live.Status);
        Assert.Contains(DeviceTelemetryReasons.MediaJam, live.Telemetry.Reasons);
        Assert.Contains(DeviceTelemetryReasons.DoorOpen, live.Telemetry.Reasons);
        Assert.Equal(3, live.Telemetry.QueueDepth);
        Assert.True(live.Telemetry.Live);
    }

    [Fact]
    public void Json_WritesNullPercentAndUnknownTotals()
    {
        var options = new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
        };
        var supply = JsonSerializer.Serialize(new DeviceSupplyTelemetry("Cyan", null), options);
        Assert.Contains("\"percent\":null", supply.Replace(" ", ""));
        var progress = JsonSerializer.Serialize(new JobProgress("submitting", 0, null), options);
        Assert.Contains("\"total\":null", progress.Replace(" ", ""));
    }

    private static byte[] CanonIdle() => Packet(fields =>
    {
        fields.Integer("printer-state", 3);
        fields.Text("printer-state-reasons", "media-empty-report");
        fields.Boolean("printer-is-accepting-jobs", true);
        fields.Integer("queued-job-count", 0);
        fields.Text("media-source-supported", "auto");
        foreach (var source in new[] { "tray-1", "tray-2", "tray-3", "tray-4", "by-pass-tray" })
            fields.Text("", source);
        fields.Octet("printer-input-tray", "type=other;mediafeed=0;mediaxfeed=0;maxcapacity=550;level=0;status=5;name=auto;");
        fields.Octet("", "type=sheetFeedAutoNonRemovableTray;maxcapacity=550;level=0;status=3;name=Drawer 1;");
        fields.Octet("", "type=sheetFeedAutoNonRemovableTray;maxcapacity=550;level=0;status=4;name=Drawer 2;");
        fields.Octet("", "type=sheetFeedAutoNonRemovableTray;maxcapacity=550;level=0;status=4;name=Drawer 3;");
        fields.Octet("", "type=sheetFeedAutoNonRemovableTray;maxcapacity=550;level=0;status=4;name=Drawer 4;");
        fields.Octet("", "type=sheetFeedManual;maxcapacity=100;level=200;status=0;name=Stack Bypass;");
        fields.Text("marker-names", "Black Toner", 0x41);
        fields.Text("", "Cyan Toner", 0x41);
        fields.Integer("marker-levels", 80);
        fields.Integer("", 10);
        fields.Octet("printer-supply", "type=toner;colorantName=Yellow;level=1;maxcapacity=100;");
    });

    private static byte[] Packet(Action<IppWriter> write)
    {
        using var stream = new MemoryStream();
        stream.Write([1, 1, 0, 0, 0, 0, 0, 1, 4]);
        var writer = new IppWriter(stream);
        write(writer);
        stream.WriteByte(3);
        return stream.ToArray();
    }

    private sealed class IppWriter(MemoryStream stream)
    {
        public void Text(string name, string value, byte tag = 0x44) => Field(tag, name, Encoding.UTF8.GetBytes(value));
        public void Octet(string name, string value) => Field(0x30, name, Encoding.UTF8.GetBytes(value));
        public void Boolean(string name, bool value) => Field(0x22, name, [(byte)(value ? 1 : 0)]);
        public void Integer(string name, int value)
        {
            Span<byte> bytes = stackalloc byte[4];
            BinaryPrimitives.WriteInt32BigEndian(bytes, value);
            Field(0x21, name, bytes.ToArray());
        }

        private void Field(byte tag, string name, byte[] value)
        {
            stream.WriteByte(tag);
            stream.Write([(byte)(name.Length >> 8), (byte)name.Length]);
            stream.Write(Encoding.ASCII.GetBytes(name));
            stream.Write([(byte)(value.Length >> 8), (byte)value.Length]);
            stream.Write(value);
        }
    }
}
