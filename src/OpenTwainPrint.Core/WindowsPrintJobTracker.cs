using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace OpenTwainPrint.Core;

[SupportedOSPlatform("windows")]
internal sealed class WindowsPrintJobTracker : IPrintJobTracker
{
    private static readonly TimeSpan NativeTimeout = TimeSpan.FromMilliseconds(900);
    private const int MaxConcurrent = 4;
    private static readonly object Gate = new();
    private static readonly Dictionary<string, Task<NativeJobObservation?>> Pending = new(StringComparer.Ordinal);

    internal static readonly WindowsPrintJobTracker Instance = new();

    public async Task<NativeJobObservation?> QueryAsync(
        PrintJobBinding binding, DeviceAdapter? device, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (device is null || !uint.TryParse(binding.ExternalJobId, out var spoolerId) || spoolerId == 0)
            return Unavailable(binding.ExternalJobId ?? "", binding.Binding, "unverified");

        var key = device.Name + "\0" + spoolerId;
        Task<NativeJobObservation?> operation;
        lock (Gate)
        {
            if (!Pending.TryGetValue(key, out operation!))
            {
                if (Pending.Count >= MaxConcurrent)
                    return Unavailable(spoolerId.ToString(), binding.Binding);
                var name = device.Name;
                var otpJobId = binding.JobId;
                var token = binding.Binding;
                operation = Task.Factory.StartNew(() =>
                {
                    try { return Read(name, spoolerId, otpJobId, token); }
                    catch (Exception) { return Unavailable(spoolerId.ToString(), token); }
                    finally { lock (Gate) Pending.Remove(key); }
                }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
                Pending.Add(key, operation);
            }
        }

        try { return await operation.WaitAsync(NativeTimeout, cancellationToken).ConfigureAwait(false); }
        catch (TimeoutException) { return Unavailable(spoolerId.ToString(), binding.Binding); }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
    }

    internal static NativeJobObservation? FromJobInfo(
        uint requestedId, uint reportedId, string? document, int status, int pagesPrinted, int totalPages,
        string otpJobId, string binding)
    {
        if (requestedId == 0 || reportedId != requestedId) return null;
        if (!PrintJobIdentity.MatchesDocument(document, otpJobId)) return null;
        var mapped = WindowsJobStatusMap.Map(status);
        return new NativeJobObservation(
            PrintJobSources.Windows,
            requestedId.ToString(),
            binding,
            mapped.State,
            mapped.Reasons,
            pagesPrinted >= 0 ? pagesPrinted : null,
            totalPages > 0 ? totalPages : null,
            null,
            null,
            DateTimeOffset.UtcNow,
            Live: true);
    }

    private static NativeJobObservation? Read(string printerName, uint spoolerId, string otpJobId, string binding)
    {
        if (!OpenPrinter(printerName, out var handle, 0)) return Unavailable(spoolerId.ToString(), binding);
        try
        {
            GetJob(handle, spoolerId, 1, 0, 0, out var needed);
            if (needed is 0 or > 1024 * 1024) return Unavailable(spoolerId.ToString(), binding);
            var buffer = Marshal.AllocHGlobal(checked((int)needed));
            try
            {
                if (!GetJob(handle, spoolerId, 1, buffer, needed, out _)) return Unavailable(spoolerId.ToString(), binding);
                var info = Marshal.PtrToStructure<JobInfo1>(buffer);
                return FromJobInfo(spoolerId, info.JobId, Marshal.PtrToStringUni(info.Document), (int)info.Status,
                    (int)info.PagesPrinted, (int)info.TotalPages, otpJobId, binding)
                    ?? Unavailable(spoolerId.ToString(), binding, "unverified");
            }
            finally { Marshal.FreeHGlobal(buffer); }
        }
        finally { ClosePrinter(handle); }
    }

    private static NativeJobObservation Unavailable(string spoolerId, string binding, string reason = "unavailable") =>
        new(PrintJobSources.Windows, spoolerId, binding, PrintTrackingStates.Unavailable,
            [reason], null, null, null, null, DateTimeOffset.UtcNow, Live: false);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct JobInfo1
    {
        public uint JobId;
        public nint PrinterName;
        public nint MachineName;
        public nint UserName;
        public nint Document;
        public nint Datatype;
        public nint StatusText;
        public uint Status;
        public uint Priority;
        public uint Position;
        public uint TotalPages;
        public uint PagesPrinted;
        public SystemTime Submitted;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SystemTime
    {
        public ushort Year, Month, DayOfWeek, Day, Hour, Minute, Second, Milliseconds;
    }

    [DllImport("winspool.drv", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool OpenPrinter(string name, out nint handle, nint defaults);
    [DllImport("winspool.drv", SetLastError = true)]
    private static extern bool ClosePrinter(nint handle);
    [DllImport("winspool.drv", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool GetJob(nint handle, uint jobId, uint level, nint buffer, uint size, out uint needed);
}
