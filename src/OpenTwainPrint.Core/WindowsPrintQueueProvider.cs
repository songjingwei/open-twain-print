using System.ComponentModel;
using System.Net;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace OpenTwainPrint.Core;

public sealed class WindowsPrintQueueProvider : IDeviceProvider
{
    private const uint EnumerateInstalledQueues = 0x00000002 | 0x00000004; // LOCAL | CONNECTIONS
    private const int InsufficientBuffer = 122;
    private readonly Func<IReadOnlyList<DeviceAdapter>>? _enumerate;
    private readonly TimeSpan _discoveryTimeout;
    private readonly object _discoveryGate = new();
    private PendingDiscovery? _pending;
    private IReadOnlyList<DeviceAdapter> _lastSuccessful = [];

    public WindowsPrintQueueProvider() : this(
        OperatingSystem.IsWindows() ? ReadInstalledQueues : null, TimeSpan.FromSeconds(1))
    {
    }

    internal WindowsPrintQueueProvider(Func<IReadOnlyList<DeviceAdapter>>? enumerate, TimeSpan discoveryTimeout)
    {
        _enumerate = enumerate;
        _discoveryTimeout = discoveryTimeout;
    }

    public IReadOnlyList<DeviceAdapter> Discover()
    {
        if (_enumerate is null)
        {
            return [];
        }

        PendingDiscovery pending;
        lock (_discoveryGate)
        {
            if (_pending is null)
            {
                // A blocked spooler call owns one dedicated thread and never multiplies on refresh.
                var enumeration = Task.Factory.StartNew(_enumerate, CancellationToken.None,
                    TaskCreationOptions.LongRunning, TaskScheduler.Default);
                _pending = new PendingDiscovery(enumeration, Task.WhenAny(enumeration, Task.Delay(_discoveryTimeout)));
            }

            pending = _pending;
        }

        pending.BoundedWait.GetAwaiter().GetResult();
        lock (_discoveryGate)
        {
            if (!pending.Enumeration.IsCompleted)
            {
                return _lastSuccessful;
            }

            if (ReferenceEquals(_pending, pending))
            {
                _pending = null;
                _lastSuccessful = pending.Enumeration.IsCompletedSuccessfully ? pending.Enumeration.Result : [];
            }
        }

        return pending.Enumeration.GetAwaiter().GetResult();
    }

    private sealed record PendingDiscovery(Task<IReadOnlyList<DeviceAdapter>> Enumeration, Task BoundedWait);

    public DeviceAdapter? Find(string deviceId) => Discover().FirstOrDefault(device => device.DeviceId == deviceId);

    private static IReadOnlyList<DeviceAdapter> ReadInstalledQueues()
    {
        if (EnumPrinters(EnumerateInstalledQueues, null, 2, IntPtr.Zero, 0, out var bytesNeeded, out _))
        {
            return [];
        }

        var error = Marshal.GetLastPInvokeError();
        for (var attempt = 0; attempt < 3 && error == InsufficientBuffer && bytesNeeded > 0; attempt++)
        {
            // The installed queues can change between the size query and the read.
            var bufferSize = bytesNeeded;
            var buffer = Marshal.AllocHGlobal(checked((int)bufferSize));
            try
            {
                if (EnumPrinters(EnumerateInstalledQueues, null, 2, buffer, bufferSize, out bytesNeeded, out var count))
                {
                    return ReadDevices(buffer, bufferSize, count);
                }

                error = Marshal.GetLastPInvokeError();
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
        }

        throw new Win32Exception(error, "Could not enumerate installed Windows print queues.");
    }

    private static DeviceAdapter[] ReadDevices(IntPtr buffer, uint bufferSize, uint count)
    {
        var stride = Marshal.SizeOf<PrinterInfo2>();
        if (count > bufferSize / stride)
        {
            throw new InvalidDataException("The Windows print spooler returned an invalid queue count.");
        }

        var devices = new List<DeviceAdapter>();
        for (var index = 0; index < count; index++)
        {
            var queue = Marshal.PtrToStructure<PrinterInfo2>(IntPtr.Add(buffer, index * stride));
            var name = Marshal.PtrToStringUni(queue.PrinterName);
            if (!string.IsNullOrWhiteSpace(name))
            {
                devices.Add(MapQueue(name, Marshal.PtrToStringUni(queue.PortName),
                    Marshal.PtrToStringUni(queue.DriverName), queue.Attributes, queue.Status));
            }
        }

        return devices.OrderBy(device => device.Name, StringComparer.OrdinalIgnoreCase).ToArray();
    }

    internal static DeviceAdapter MapQueue(string name, string? port, string? driver, uint attributes, uint status)
    {
        // Queue names are unique case-insensitively on the system. Port, driver and status can change.
        var identity = SHA256.HashData(Encoding.UTF8.GetBytes(name.ToUpperInvariant()));
        var (connectionType, protocol) = GetConnection(name, port ?? "", (PrinterAttributes)attributes);
        return new DeviceAdapter(
            $"win-print-{Convert.ToHexStringLower(identity)}", name, GetStatus((PrinterStatus)status, (PrinterAttributes)attributes),
            Mock: false, Capabilities: new([], [], [], [], [], [], 0), Scanner: null, Printer: null,
            ConnectionType: connectionType, Protocol: protocol,
            DriverName: string.IsNullOrWhiteSpace(driver) ? null : driver, DiscoveryOnly: true, IsPrintQueue: true);
    }

    private static (string Type, string? Protocol) GetConnection(string name, string port, PrinterAttributes attributes)
    {
        if (name.StartsWith(@"\\", StringComparison.Ordinal) || port.StartsWith(@"\\", StringComparison.Ordinal))
            return ("network", "smb");
        if (port.StartsWith("WSD-", StringComparison.OrdinalIgnoreCase))
            return ("network", "wsd");
        if (port.StartsWith("ipps:", StringComparison.OrdinalIgnoreCase))
            return ("network", "ipps");
        if (port.StartsWith("ipp:", StringComparison.OrdinalIgnoreCase))
            return ("network", "ipp");
        if (port.StartsWith("IP_", StringComparison.OrdinalIgnoreCase) || IPAddress.TryParse(port, out _) ||
            (attributes & PrinterAttributes.Network) != 0)
            return ("network", null);
        if (port.StartsWith("USB", StringComparison.OrdinalIgnoreCase) ||
            port.StartsWith("DOT4_", StringComparison.OrdinalIgnoreCase))
            return ("usb", null);
        if (port.ToUpperInvariant() is "FILE:" or "PORTPROMPT:" or "NUL:" or "XPSPORT:" or "SHRFAX:" ||
            port.StartsWith("Microsoft.Office.OneNote_", StringComparison.OrdinalIgnoreCase))
            return ("virtual", null);
        return ("unknown", null);
    }

    private static string GetStatus(PrinterStatus status, PrinterAttributes attributes)
    {
        if ((status & (PrinterStatus.Offline | PrinterStatus.NotAvailable)) != 0 ||
            (attributes & PrinterAttributes.WorkOffline) != 0)
            return "offline";
        if ((status & (PrinterStatus.Error | PrinterStatus.PaperJam | PrinterStatus.PaperOut | PrinterStatus.PaperProblem |
            PrinterStatus.OutputBinFull | PrinterStatus.NoToner | PrinterStatus.UserIntervention | PrinterStatus.DoorOpen)) != 0)
            return "error";
        if ((status & PrinterStatus.Paused) != 0)
            return "paused";
        if ((status & (PrinterStatus.IoActive | PrinterStatus.Busy | PrinterStatus.Printing | PrinterStatus.Processing)) != 0)
            return "busy";
        return status == 0 ? "online" : "unknown";
    }

    [Flags]
    private enum PrinterAttributes : uint
    {
        Network = 0x00000010,
        WorkOffline = 0x00000400,
    }

    [Flags]
    private enum PrinterStatus : uint
    {
        Paused = 0x00000001,
        Error = 0x00000002,
        PaperJam = 0x00000008,
        PaperOut = 0x00000010,
        PaperProblem = 0x00000040,
        Offline = 0x00000080,
        IoActive = 0x00000100,
        Busy = 0x00000200,
        Printing = 0x00000400,
        OutputBinFull = 0x00000800,
        NotAvailable = 0x00001000,
        Processing = 0x00004000,
        NoToner = 0x00040000,
        UserIntervention = 0x00100000,
        DoorOpen = 0x00400000,
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PrinterInfo2
    {
        public IntPtr ServerName;
        public IntPtr PrinterName;
        public IntPtr ShareName;
        public IntPtr PortName;
        public IntPtr DriverName;
        public IntPtr Comment;
        public IntPtr Location;
        public IntPtr DevMode;
        public IntPtr SeparatorFile;
        public IntPtr PrintProcessor;
        public IntPtr DataType;
        public IntPtr Parameters;
        public IntPtr SecurityDescriptor;
        public uint Attributes;
        public uint Priority;
        public uint DefaultPriority;
        public uint StartTime;
        public uint UntilTime;
        public uint Status;
        public uint JobCount;
        public uint AveragePagesPerMinute;
    }

    [DllImport("winspool.drv", EntryPoint = "EnumPrintersW", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumPrinters(
        uint flags, string? name, uint level, IntPtr buffer, uint bufferSize, out uint bytesNeeded, out uint count);
}
