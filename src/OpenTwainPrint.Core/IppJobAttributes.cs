using System.Buffers.Binary;
using System.Text;

namespace OpenTwainPrint.Core;

internal static class IppJobAttributes
{
    internal static byte[] GetJobAttributes(Uri printer, int jobId, params string[] names)
    {
        using var stream = new MemoryStream();
        stream.Write([1, 1, 0, 0x09, 0, 0, 0, 1, 1]);
        void Text(byte tag, string name, string value)
        {
            var nameBytes = Encoding.ASCII.GetBytes(name);
            var valueBytes = Encoding.UTF8.GetBytes(value);
            stream.WriteByte(tag);
            WriteLength(stream, nameBytes.Length);
            stream.Write(nameBytes);
            WriteLength(stream, valueBytes.Length);
            stream.Write(valueBytes);
        }
        Text(0x47, "attributes-charset", "utf-8");
        Text(0x48, "attributes-natural-language", "en");
        Text(0x45, "printer-uri", printer.AbsoluteUri);
        Span<byte> id = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(id, jobId);
        stream.WriteByte(0x21);
        WriteLength(stream, "job-id".Length);
        stream.Write(Encoding.ASCII.GetBytes("job-id"));
        WriteLength(stream, 4);
        stream.Write(id);
        for (var i = 0; i < names.Length; i++)
            Text(0x44, i == 0 ? "requested-attributes" : "", names[i]);
        stream.WriteByte(3);
        return stream.ToArray();
    }

    internal static readonly string[] Requested =
    [
        "job-id", "job-name", "job-state", "job-state-reasons",
        "job-impressions", "job-impressions-completed",
        "job-media-sheets", "job-media-sheets-completed"
    ];

    // Print-Job can omit job-name. The subsequent query must verify it.
    internal static bool TryBindSubmittedJob(ReadOnlySpan<byte> data, string expectedName, out int jobId) =>
        TryRead(data, out jobId, out var name, out _, out _, out _, out _, out _, out _) &&
        (name is null || string.Equals(name, expectedName, StringComparison.Ordinal));

    internal static bool TryRead(
        ReadOnlySpan<byte> data,
        out int jobId,
        out string? jobName,
        out int? state,
        out string[] reasons,
        out int? impressions,
        out int? impressionsCompleted,
        out int? sheets,
        out int? sheetsCompleted)
    {
        jobId = 0;
        jobName = null;
        state = null;
        reasons = [];
        impressions = impressionsCompleted = sheets = sheetsCompleted = null;
        if (data.Length < 9 || data[0] is not (1 or 2) ||
            BinaryPrimitives.ReadInt32BigEndian(data[4..]) != 1) return false;
        if (BinaryPrimitives.ReadUInt16BigEndian(data[2..]) >= 0x400) return false;
        data = data[8..];
        byte group = 0;
        var sawJobGroup = false;
        var ended = false;
        string name = "";
        var reasonList = new List<string>();
        while (!data.IsEmpty)
        {
            var tag = data[0];
            data = data[1..];
            if (tag < 0x10)
            {
                if (ended) return false;
                if (tag == 3)
                {
                    ended = data.IsEmpty;
                    break;
                }
                if (tag == 2)
                {
                    if (sawJobGroup) return false;
                    sawJobGroup = true;
                }
                group = tag;
                name = "";
                continue;
            }
            if (!IppPaperSizes.ReadField(ref data, out var key) || !IppPaperSizes.ReadField(ref data, out var value))
                return false;
            if (!key.IsEmpty) name = Encoding.ASCII.GetString(key);
            if (group != 2) continue;
            if (name is "job-uri" or "job-printer-uri" or "job-originating-user-name" or "job-originating-host-name")
                continue;
            if (name == "job-id")
            {
                if (jobId != 0 || IppAttributes.Integer(tag, value) is not { } id || id <= 0) return false;
                jobId = id;
            }
            else if (name == "job-name")
            {
                if (jobName is not null || tag is not (0x42 or 0x41)) return false;
                jobName = Encoding.UTF8.GetString(value);
            }
            else if (name == "job-state")
            {
                if (state is not null || IppAttributes.Integer(tag, value) is not { } code || code < 3) return false;
                state = code;
            }
            else if (name == "job-state-reasons")
            {
                if (tag != 0x44) return false;
                var keyword = Encoding.ASCII.GetString(value);
                if (keyword.Length is 0 or > 127 || !keyword.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_'))
                    return false;
                var reason = DeviceTelemetryReasons.Normalize(keyword);
                if (reason.Length > 0) reasonList.Add(reason);
            }
            else if (name == "job-impressions")
            {
                if (!TryCount(tag, value, ref impressions)) return false;
            }
            else if (name == "job-impressions-completed")
            {
                if (!TryCount(tag, value, ref impressionsCompleted)) return false;
            }
            else if (name == "job-media-sheets")
            {
                if (!TryCount(tag, value, ref sheets)) return false;
            }
            else if (name == "job-media-sheets-completed")
            {
                if (!TryCount(tag, value, ref sheetsCompleted)) return false;
            }
        }
        if (!ended || jobId <= 0) return false;
        reasons = reasonList.Distinct(StringComparer.Ordinal).ToArray();
        return true;
    }

    internal static NativeJobObservation? ToObservation(int expectedId, string expectedName, ReadOnlySpan<byte> data)
    {
        if (!TryRead(data, out var jobId, out var jobName, out var state, out var reasons,
                out var impressions, out var impressionsCompleted, out var sheets, out var sheetsCompleted))
            return null;
        if (jobId != expectedId || !string.Equals(jobName, expectedName, StringComparison.Ordinal))
            return null;
        return new NativeJobObservation(
            PrintJobSources.Ipp,
            jobId.ToString(),
            expectedName,
            state is { } code ? IppJobStatusMap.Map(code) : PrintTrackingStates.Unknown,
            reasons,
            impressionsCompleted,
            impressions,
            sheetsCompleted,
            sheets,
            DateTimeOffset.UtcNow,
            Live: true);
    }

    private static bool TryCount(byte tag, ReadOnlySpan<byte> value, ref int? target)
    {
        if (target is not null) return false;
        if (IppAttributes.Integer(tag, value) is not { } count || count < 0) return false;
        target = count;
        return true;
    }

    private static void WriteLength(Stream stream, int length)
    {
        stream.WriteByte((byte)(length >> 8));
        stream.WriteByte((byte)length);
    }
}
