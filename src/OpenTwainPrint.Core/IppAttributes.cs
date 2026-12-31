using System.Buffers.Binary;
using System.Text;

namespace OpenTwainPrint.Core;

internal static class IppAttributes
{
    internal static byte[] GetPrinterAttributes(Uri printer, params string[] names)
    {
        using var stream = new MemoryStream();
        stream.Write([1, 1, 0, 0x0b, 0, 0, 0, 1, 1]);
        void Text(string text)
        {
            var bytes = Encoding.UTF8.GetBytes(text);
            Span<byte> length = stackalloc byte[2];
            BinaryPrimitives.WriteUInt16BigEndian(length, checked((ushort)bytes.Length));
            stream.Write(length);
            stream.Write(bytes);
        }
        void Attribute(byte tag, string name, string value)
        {
            stream.WriteByte(tag);
            Text(name);
            Text(value);
        }
        Attribute(0x47, "attributes-charset", "utf-8");
        Attribute(0x48, "attributes-natural-language", "en");
        Attribute(0x45, "printer-uri", printer.AbsoluteUri);
        for (var i = 0; i < names.Length; i++)
            Attribute(0x44, i == 0 ? "requested-attributes" : "", names[i]);
        stream.WriteByte(3);
        return stream.ToArray();
    }

    internal static bool TryRead(ReadOnlySpan<byte> data, out List<(string Name, byte Tag, byte[] Value)> printer, string[]? requested = null)
    {
        printer = [];
        if (data.Length < 9 || data[0] is not (1 or 2) ||
            BinaryPrimitives.ReadInt32BigEndian(data[4..]) != 1) return false;
        var status = BinaryPrimitives.ReadUInt16BigEndian(data[2..]);
        if (status >= 0x100) return false;
        data = data[8..];
        byte group = 0;
        int collectionDepth = 0;
        string name = "";
        while (!data.IsEmpty)
        {
            var tag = data[0];
            data = data[1..];
            if (tag < 0x10)
            {
                if (collectionDepth != 0) return false;
                if (tag == 3) return data.IsEmpty;
                group = tag;
                name = "";
                continue;
            }
            if (!IppPaperSizes.ReadField(ref data, out var key) || !IppPaperSizes.ReadField(ref data, out var value))
                return false;
            if (collectionDepth == 0 && !key.IsEmpty)
                name = key.Length <= 255 ? Encoding.ASCII.GetString(key) : "";
            if (tag == 0x34) collectionDepth++;
            else if (tag == 0x37)
            {
                if (collectionDepth == 0) return false;
                collectionDepth--;
            }
            else if (collectionDepth == 0 && group == 4 && value.Length <= 4096 &&
                (requested ?? IppPrinterTelemetry.RequestedAttributes).Contains(name))
                printer.Add((name, tag, value.ToArray()));
        }
        return false;
    }

    internal static string Text(ReadOnlySpan<byte> value) => Encoding.UTF8.GetString(value);

    internal static int? Integer(byte tag, ReadOnlySpan<byte> value) =>
        tag is 0x21 or 0x23 && value.Length == 4 ? BinaryPrimitives.ReadInt32BigEndian(value) : null;

    internal static bool? Boolean(byte tag, ReadOnlySpan<byte> value) =>
        tag == 0x22 && value.Length == 1 && value[0] <= 1 ? value[0] == 1 : null;
}
