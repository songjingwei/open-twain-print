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
    private readonly BoundedDeviceDiscovery? _discovery;

    public WindowsPrintQueueProvider() : this(
        OperatingSystem.IsWindows() ? ReadInstalledQueues : null, TimeSpan.FromSeconds(1))
    {
    }

    internal WindowsPrintQueueProvider(Func<IReadOnlyList<DeviceAdapter>>? enumerate, TimeSpan discoveryTimeout)
    {
        if (enumerate is not null)
        {
            _discovery = new BoundedDeviceDiscovery(() => Task.FromResult(enumerate()), discoveryTimeout);
        }
    }

    public IReadOnlyList<DeviceAdapter> Discover() => _discovery is null ? [] : _discovery.DiscoverAsync().GetAwaiter().GetResult();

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
                var device = MapQueue(name, Marshal.PtrToStringUni(queue.PortName),
                    Marshal.PtrToStringUni(queue.DriverName), queue.Attributes, queue.Status);
                if (OperatingSystem.IsWindows() && RuntimeInformation.ProcessArchitecture == Architecture.X64 &&
                    device.ConnectionType is "network" or "usb")
                    device = WindowsPdfPrinter.Enable(device);
                devices.Add(device);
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
            $"win-print-{Convert.ToHexStringLower(identity)}", name, WindowsSpoolerTelemetry.MapStatus(status, attributes),
            Mock: false, Capabilities: new([], [], [], [], [], [], 0), Scanner: null, Printer: null,
            ConnectionType: connectionType, Protocol: protocol,
            DriverName: string.IsNullOrWhiteSpace(driver) ? null : driver, DiscoveryOnly: true, IsPrintQueue: true)
        { QueuePort = port };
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

    internal static DeviceLiveSnapshot? ReadLive(DeviceAdapter device)
    {
        if (!OperatingSystem.IsWindows() || string.IsNullOrWhiteSpace(device.Name)) return null;
        if (!OpenPrinter(device.Name, out var handle, 0)) return null;
        try
        {
            GetPrinter(handle, 2, IntPtr.Zero, 0, out var needed);
            if (needed < Marshal.SizeOf<PrinterInfo2>() || needed > 1024 * 1024) return null;
            var buffer = Marshal.AllocHGlobal(checked((int)needed));
            try
            {
                if (!GetPrinter(handle, 2, buffer, needed, out _)) return null;
                var info = Marshal.PtrToStructure<PrinterInfo2>(buffer);
                return WindowsSpoolerTelemetry.Read(info.Status, info.Attributes, info.JobCount);
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
        }
        finally
        {
            ClosePrinter(handle);
        }
    }

    [Flags]
    private enum PrinterAttributes : uint
    {
        Network = 0x00000010,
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

    [DllImport("winspool.drv", EntryPoint = "OpenPrinterW", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool OpenPrinter(string name, out nint handle, nint defaults);

    [DllImport("winspool.drv", ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ClosePrinter(nint handle);

    [DllImport("winspool.drv", EntryPoint = "GetPrinterW", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetPrinter(nint handle, uint level, IntPtr buffer, uint bufferSize, out uint needed);
}
