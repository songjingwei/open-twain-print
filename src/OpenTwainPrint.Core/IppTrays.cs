using System.Buffers.Binary;
using System.Net.Http.Headers;
using System.Text;

namespace OpenTwainPrint.Core;

// Queue discovery is bound to the installed port. Direct jobs use a verified
// NetworkPrinterProfile. Neither path accepts an endpoint from a tray or job.
internal sealed record IppTrays(Uri Printer, string Identity, string[] Sources)
{
    private static readonly HttpClient Client = new(new SocketsHttpHandler
    {
        AllowAutoRedirect = false, UseProxy = false, UseCookies = false, ConnectTimeout = TimeSpan.FromSeconds(2)
    }) { Timeout = TimeSpan.FromSeconds(60), MaxResponseContentBufferSize = 512 * 1024 };

    internal static async Task<IppTrays?> DiscoverAsync(string? port, CancellationToken token)
    {
        try
        {
            if (QueueIppEndpoint.Resolve(port) is not { } uri) return null;
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
            timeout.CancelAfter(TimeSpan.FromSeconds(2));
            using var packet = new Packet(uri, 11);
            packet.Text(0x44, "requested-attributes", "media-source-supported");
            foreach (var name in new[] { "printer-uuid", "document-format-supported", "operations-supported", "print-scaling-supported" })
                packet.Text(0x44, "", name);
            var response = await SendAsync(uri, packet.Finish(), null, timeout.Token).ConfigureAwait(false);
            return Parse(uri, response);
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or OperationCanceledException or
            UnauthorizedAccessException or System.Security.SecurityException or ArgumentException or FormatException) { return null; }
    }

    internal static IppTrays? Parse(Uri uri, ReadOnlySpan<byte> data)
    {
        if (Status(data) != 0) return null;
        data = data[8..];
        string name = "", identity = "";
        var sources = new List<string>();
        bool pdf = false, print = false, validate = false, actualSize = false;
        byte group = 0;
        while (data.Length > 0)
        {
            var tag = data[0]; data = data[1..];
            if (tag == 3)
                return pdf && print && validate && actualSize && sources.Count > 0 && identity.Length > 0
                    ? new(uri, identity, sources.Distinct().ToArray()) : null;
            if (tag < 16) { group = tag; name = ""; continue; }
            if (!IppPaperSizes.ReadField(ref data, out var key) || !IppPaperSizes.ReadField(ref data, out var value)) return null;
            if (group != 4) continue;
            if (key.Length > 0) name = Encoding.ASCII.GetString(key);
            if (name == "operations-supported" && tag == 0x23 && value.Length == 4)
            {
                var code = BinaryPrimitives.ReadInt32BigEndian(value);
                print |= code == 2; validate |= code == 4;
            }
            if (value.Length > 255) continue;
            var text = Encoding.ASCII.GetString(value);
            if (name == "printer-uuid" && tag == 0x45) identity = text;
            if (name == "document-format-supported" && tag == 0x49 && text == "application/pdf") pdf = true;
            if (name == "print-scaling-supported" && tag == 0x44 && text == "none") actualSize = true;
            if (name == "media-source-supported" && tag == 0x44 && text.StartsWith("tray-", StringComparison.Ordinal) &&
                text.Length is >= 6 and <= 8 && text[5] != '0' && text[5..].All(char.IsAsciiDigit)) sources.Add(text);
        }
        return null;
    }

    private static int Status(ReadOnlySpan<byte> data) => data.Length >= 9 && data[0] is 1 or 2 && data[^1] == 3 &&
        BinaryPrimitives.ReadInt32BigEndian(data[4..]) == 1 ? BinaryPrimitives.ReadUInt16BigEndian(data[2..]) : -1;

    internal static byte[] JobPacket(Uri uri, PrintRequest options, bool validate, string? jobName = null, NetworkPrinterProfile? direct = null)
    {
        using var packet = new Packet(uri, validate ? (byte)4 : (byte)2);
        packet.Field(0x22, "ipp-attribute-fidelity", [1]);
        packet.Text(0x49, "document-format", "application/pdf");
        if (!string.IsNullOrEmpty(jobName))
            packet.Text(0x42, "job-name", jobName);
        packet.WriteByte(2);
        if (direct is null || options.Copies > 1) packet.Integer("copies", options.Copies);
        if (direct is null || direct.HasSides)
            packet.Text(0x44, "sides", !options.Duplex ? "one-sided" : options.DuplexEdge == "shortEdge" ? "two-sided-short-edge" : "two-sided-long-edge");
        if (direct is null || direct.HasColorMode)
            packet.Text(0x44, "print-color-mode", options.Color ? "color" : "monochrome");
        if (direct is null || direct.HasScaling) packet.Text(0x44, "print-scaling", "none");
        var auto = options.PaperTray is "auto" or "default";
        if (direct != null && auto && direct.Media.TryGetValue(options.MediaSize, out var keyword))
        {
            packet.Text(0x44, "media", keyword);
            return packet.Finish();
        }
        packet.Field(0x34, "media-col", []);
        if (!auto)
        {
            packet.Text(0x4a, "", "media-source");
            packet.Text(0x44, "", options.PaperTray[4..]);
        }
        packet.Text(0x4a, "", "media-size");
        packet.Field(0x34, "", []);
        packet.Text(0x4a, "", "x-dimension");
        packet.Integer("", (int)Math.Round(options.MediaSize.WidthMm * 100));
        packet.Text(0x4a, "", "y-dimension");
        packet.Integer("", (int)Math.Round(options.MediaSize.HeightMm * 100));
        packet.Field(0x37, "", []);
        packet.Field(0x37, "", []);
        return packet.Finish();
    }

    internal async Task<NativeJobObservation?> SubmitAsync(
        string? port, PrintRequest options, byte[] pdf, string? jobName, CancellationToken token)
    {
        var current = await DiscoverAsync(port, token).ConfigureAwait(false);
        if (current?.Printer != Printer || current.Identity != Identity || !current.Sources.Contains(options.PaperTray[4..]))
            throw new JobException(409, "device.capabilityMismatch", "Printer or tray changed. Refresh devices.");
        return await SubmitVerifiedAsync(Printer, options, pdf, jobName, token).ConfigureAwait(false);
    }

    internal static async Task<NativeJobObservation?> SubmitVerifiedAsync(Uri printer, PrintRequest options,
        byte[] pdf, string? jobName, CancellationToken token, NetworkPrinterProfile? direct = null)
    {
        try
        {
            var check = await SendAsync(printer, JobPacket(printer, options, true, jobName, direct), null, token).ConfigureAwait(false);
            if (Status(check) != 0) throw new JobException(409, "device.capabilityMismatch", "Printer rejected the selected paper path.");
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or OperationCanceledException)
        {
            token.ThrowIfCancellationRequested();
            throw new JobException(409, JobErrorCodes.DeviceOffline, "IPP validation unavailable.");
        }
        token.ThrowIfCancellationRequested();
        try
        {
            var reply = await SendAsync(printer, JobPacket(printer, options, false, jobName, direct), pdf, token).ConfigureAwait(false);
            if (Status(reply) == 0)
            {
                if (jobName is null || !IppJobAttributes.TryBindSubmittedJob(reply, jobName, out var jobId))
                    return null;
                return new NativeJobObservation(
                    PrintJobSources.Ipp, jobId.ToString(), jobName, PrintTrackingStates.Pending,
                    ["submitted"], null, null, null, null, DateTimeOffset.UtcNow, Live: false);
            }
            if (Status(reply) >= 0x400) throw new JobException(409, "print.failed", "IPP printer rejected the job.");
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or OperationCanceledException) { }
        throw new JobException(409, JobErrorCodes.PrintOutcomeUnknown, "Check printer output before retrying.");
    }

    internal static async Task<byte[]> SendAsync(Uri printer, byte[] header, byte[]? pdf, CancellationToken token)
    {
        var target = new UriBuilder(printer) { Scheme = printer.Scheme == "ipps" ? "https" : "http", Port = printer.Port < 0 ? 631 : printer.Port };
        using var content = new ByteArrayContent(pdf == null ? header : [.. header, .. pdf]);
        content.Headers.ContentType = new MediaTypeHeaderValue("application/ipp");
        using var response = await Client.PostAsync(target.Uri, content, token).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        if (!string.Equals(response.Content.Headers.ContentType?.MediaType, "application/ipp", StringComparison.OrdinalIgnoreCase))
            throw new IOException("Invalid IPP response.");
        return await response.Content.ReadAsByteArrayAsync(token).ConfigureAwait(false);
    }

    private sealed class Packet : MemoryStream
    {
        public Packet(Uri printer, byte operation)
        {
            Write([1,1,0,operation,0,0,0,1,1]);
            Text(0x47, "attributes-charset", "utf-8");
            Text(0x48, "attributes-natural-language", "en");
            Text(0x45, "printer-uri", printer.AbsoluteUri);
        }
        public void Integer(string name, int value)
        {
            Span<byte> bytes = stackalloc byte[4];
            BinaryPrimitives.WriteInt32BigEndian(bytes, value);
            Field(0x21, name, bytes);
        }
        public void Text(byte tag, string name, string value) => Field(tag, name, Encoding.UTF8.GetBytes(value));
        public void Field(byte tag, string name, ReadOnlySpan<byte> value)
        {
            WriteByte(tag); Part(Encoding.ASCII.GetBytes(name)); Part(value);
        }
        private void Part(ReadOnlySpan<byte> value)
        {
            WriteByte((byte)(value.Length >> 8)); WriteByte((byte)value.Length); Write(value);
        }
        public byte[] Finish() { WriteByte(3); return ToArray(); }
    }
}
