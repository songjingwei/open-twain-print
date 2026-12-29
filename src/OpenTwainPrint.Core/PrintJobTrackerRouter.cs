namespace OpenTwainPrint.Core;

internal sealed class PrintJobTrackerRouter : IPrintJobTracker
{
    internal static readonly PrintJobTrackerRouter Windows = new(PrintJobSources.Windows);
    internal static readonly PrintJobTrackerRouter Cups = new(PrintJobSources.Cups);

    private readonly string _platform;
    private PrintJobTrackerRouter(string platform) => _platform = platform;

    public Task<NativeJobObservation?> QueryAsync(
        PrintJobBinding binding, DeviceAdapter? device, CancellationToken cancellationToken) =>
        binding.Source switch
        {
            PrintJobSources.Ipp => IppPrintJobTracker.Instance.QueryAsync(binding, device, cancellationToken),
            PrintJobSources.Windows when _platform == PrintJobSources.Windows && OperatingSystem.IsWindows() =>
                WindowsPrintJobTracker.Instance.QueryAsync(binding, device, cancellationToken),
            PrintJobSources.Cups when _platform == PrintJobSources.Cups =>
                CupsPrintJobTracker.Instance.QueryAsync(binding, device, cancellationToken),
            _ => Task.FromResult<NativeJobObservation?>(null),
        };
}
