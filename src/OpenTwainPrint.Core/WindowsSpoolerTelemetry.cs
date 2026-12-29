namespace OpenTwainPrint.Core;

internal static class WindowsSpoolerTelemetry
{
    internal const uint Paused = 0x00000001, Error = 0x00000002, PaperJam = 0x00000008, PaperOut = 0x00000010,
        PaperProblem = 0x00000040, Offline = 0x00000080, IoActive = 0x00000100, Busy = 0x00000200,
        Printing = 0x00000400, OutputBinFull = 0x00000800, NotAvailable = 0x00001000, Processing = 0x00004000,
        Initializing = 0x00008000, WarmingUp = 0x00010000, TonerLow = 0x00020000, NoToner = 0x00040000,
        UserIntervention = 0x00100000, OutOfMemory = 0x00200000, DoorOpen = 0x00400000,
        PowerSave = 0x01000000, WorkOffline = 0x00000400;

    internal static DeviceLiveSnapshot Read(uint status, uint attributes, uint jobCount)
    {
        var reasons = new List<string>();
        if ((status & Offline) != 0 || (status & NotAvailable) != 0 || (attributes & WorkOffline) != 0)
            reasons.Add(DeviceTelemetryReasons.Offline);
        if ((status & PaperJam) != 0) reasons.Add(DeviceTelemetryReasons.MediaJam);
        if ((status & PaperOut) != 0) reasons.Add(DeviceTelemetryReasons.MediaEmpty);
        if ((status & PaperProblem) != 0) reasons.Add("paper-problem");
        if ((status & OutputBinFull) != 0) reasons.Add(DeviceTelemetryReasons.OutputAreaFull);
        if ((status & TonerLow) != 0) reasons.Add(DeviceTelemetryReasons.TonerLow);
        if ((status & WarmingUp) != 0) reasons.Add("printer-warming-up");
        if ((status & Initializing) != 0) reasons.Add("initializing");
        if ((status & PowerSave) != 0) reasons.Add("power-save");
        if ((status & OutOfMemory) != 0) reasons.Add("memory-exhausted");
        if ((status & NoToner) != 0) reasons.Add(DeviceTelemetryReasons.TonerEmpty);
        if ((status & DoorOpen) != 0) reasons.Add(DeviceTelemetryReasons.DoorOpen);
        if ((status & Paused) != 0) reasons.Add(DeviceTelemetryReasons.Paused);
        if ((status & UserIntervention) != 0) reasons.Add("user-intervention");
        if ((status & Error) != 0) reasons.Add("error");
        var mapped = DeviceTelemetryReasons.Distinct(reasons);
        return new DeviceLiveSnapshot(
            MapStatus(status, attributes),
            new DeviceTelemetry(DateTimeOffset.UtcNow, DeviceTelemetrySources.WindowsSpooler, Live: true, mapped,
                [], [], QueueDepth: jobCount <= int.MaxValue ? (int)jobCount : null));
    }

    internal static string MapStatus(uint status, uint attributes)
    {
        if ((status & (Offline | NotAvailable)) != 0 || (attributes & WorkOffline) != 0) return "offline";
        if ((status & (Error | PaperJam | PaperOut | PaperProblem | OutputBinFull | NoToner | UserIntervention | DoorOpen | OutOfMemory)) != 0)
            return "error";
        if ((status & Paused) != 0) return "paused";
        if ((status & (IoActive | Busy | Printing | Processing | Initializing | WarmingUp)) != 0) return "busy";
        return (status & ~(TonerLow | PowerSave)) == 0 ? "online" : "unknown";
    }
}
