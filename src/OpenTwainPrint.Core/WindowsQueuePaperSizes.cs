using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Text;

namespace OpenTwainPrint.Core;

/// <summary>On-demand read-only driver queries, independent of queue enumeration.</summary>
public sealed class WindowsQueuePaperSizes
{
    private const int MaxConcurrentDrivers = 4;
    private readonly Dictionary<string, Task<PaperSizeCapabilities?>> _pending = new();
    private readonly Func<DeviceAdapter, PaperSizeCapabilities?> _read;
    private readonly TimeSpan _timeout;

    public WindowsQueuePaperSizes() : this(ReadDriver, TimeSpan.FromSeconds(2)) { }

    internal WindowsQueuePaperSizes(Func<DeviceAdapter, PaperSizeCapabilities?> read, TimeSpan timeout)
    {
        _read = read;
        _timeout = timeout;
    }

    public async Task<PaperSizeCapabilities?> QueryAsync(DeviceAdapter queue, CancellationToken cancellationToken = default)
    {
        if (!queue.IsPrintQueue || !queue.DiscoveryOnly || cancellationToken.IsCancellationRequested) return null;
        var driver = QueryDriverAsync(queue, cancellationToken);
        var ipp = await QueueIppEndpoint.QueryAsync(queue.QueuePort, cancellationToken).ConfigureAwait(false);
        return Combine(await driver.ConfigureAwait(false), ipp);
    }

    internal static PaperSizeCapabilities? Combine(PaperSizeCapabilities? driver, PaperSizeCapabilities? ipp)
    {
        if (driver is null) return ipp;
        if (ipp is null) return driver;
        PaperSizeCapabilities[] sources = [driver, ipp];
        return PaperSizeCatalog.Union(sources)! with { Sources = sources };
    }

    private async Task<PaperSizeCapabilities?> QueryDriverAsync(DeviceAdapter queue, CancellationToken cancellationToken)
    {
        Task<PaperSizeCapabilities?> pending;
        lock (_pending)
        {
            if (!_pending.TryGetValue(queue.DeviceId, out pending!))
            {
                // A native call cannot be cancelled. Keep its slot until it actually returns,
                // even if the caller times out or a new catalog snapshot is published.
                if (_pending.Count >= MaxConcurrentDrivers) return null;
                pending = Task.Factory.StartNew(() =>
                {
                    try { return _read(queue); }
                    catch (Exception) { return null; }
                    finally { lock (_pending) _pending.Remove(queue.DeviceId); }
                }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
                _pending.Add(queue.DeviceId, pending);
            }
        }
        try { return await pending.WaitAsync(_timeout, cancellationToken).ConfigureAwait(false); }
        catch (TimeoutException) { return null; }
    }

    private const ushort Fields = 1, Papers = 2, PaperSize = 3, MinExtent = 4, MaxExtent = 5, PaperNames = 16;
    private const int MaxForms = ushort.MaxValue + 1; // DC_PAPERS uses WORD identifiers
    private const int NameBytes = 64 * sizeof(char);

    internal static CustomPaperSizeRange[] PrintableRanges(DeviceAdapter queue)
    {
        int Query(ushort field) => DeviceCapabilitiesW(queue.Name, queue.QueuePort, field, null, IntPtr.Zero);
        return CustomRanges(Query(Fields), Query(MinExtent), Query(MaxExtent));
    }

    private static PaperSizeCapabilities? ReadDriver(DeviceAdapter queue)
    {
        if (!OperatingSystem.IsWindows()) return null;
        return ReadCapabilities((capability, output) =>
            DeviceCapabilitiesW(queue.Name, queue.QueuePort, capability, output, IntPtr.Zero));
    }

    internal static PaperSizeCapabilities? ReadCapabilities(Func<ushort, byte[]?, int> query)
    {
        // Drivers can expose either family independently, including custom-only queues.
        var ranges = CustomRanges(query(Fields, null), query(MinExtent, null), query(MaxExtent, null));
        var sizes = ReadForms(query);
        return sizes.Length == 0 && ranges.Length == 0 ? null : new(sizes, ranges, "windowsDeviceCapabilities");
    }

    private static PaperSizeInfo[] ReadForms(Func<ushort, byte[]?, int> query)
    {
        // DeviceCapabilitiesW takes no buffer length. Allow for forms being added between
        // the count and data calls. Read only complete, index-aligned arrays.
        var count = query(PaperSize, null);
        if (count is <= 0 or > MaxForms) return [];
        var points = new byte[MaxForms * 8];
        if (query(PaperSize, points) != count) return [];
        var names = new byte[MaxForms * NameBytes];
        var ids = new byte[MaxForms * 2];
        var hasNames = query(PaperNames, names) == count;
        var hasIds = query(Papers, ids) == count;
        var sizes = new List<PaperSizeInfo>(count);
        for (var i = 0; i < count; i++)
        {
            var width = BinaryPrimitives.ReadInt32LittleEndian(points.AsSpan(i * 8));
            var height = BinaryPrimitives.ReadInt32LittleEndian(points.AsSpan(i * 8 + 4));
            if (width <= 0 || height <= 0) continue;
            var name = hasNames ? Encoding.Unicode.GetString(names, i * NameBytes, NameBytes) : "";
            var end = name.IndexOf('\0');
            if (end >= 0) name = name[..end];
            if (string.IsNullOrWhiteSpace(name))
            {
                name = hasIds ? $"DMPAPER {BinaryPrimitives.ReadUInt16LittleEndian(ids.AsSpan(i * 2))}"
                    : FormattableString.Invariant($"{width / 10d} × {height / 10d} mm");
            }
            sizes.Add(new(name, width / 10d, height / 10d));
        }
        return sizes.ToArray();
    }

    internal static CustomPaperSizeRange[] CustomRanges(int fields, int min, int max)
    {
        // DC_MINEXTENT/MAXEXTENT can simply describe the smallest/largest fixed forms.
        // IDs >= DMPAPER_USER can also be vendor-defined fixed forms. Require both
        // DM_PAPERLENGTH and DM_PAPERWIDTH before advertising variable dimensions.
        const int dimensions = 0x4 | 0x8;
        if (fields == -1 || (fields & dimensions) != dimensions || min == -1 || max == -1) return [];
        var minWidth = min & 0xffff;
        var minHeight = min >>> 16;
        var maxWidth = max & 0xffff;
        var maxHeight = max >>> 16;
        if (minWidth == 0 || minHeight == 0 || maxWidth < minWidth || maxHeight < minHeight || min == max) return [];
        // Extents are tenths of a millimetre. The driver does not report a step here.
        return [new(maxWidth / 10d, maxHeight / 10d, minWidth / 10d, minHeight / 10d)];
    }

    [DllImport("winspool.drv", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int DeviceCapabilitiesW(string device, string? port, ushort capability,
        [Out] byte[]? output, IntPtr devMode);
}
