using System.Text.Json;

namespace OpenTwainPrint.Core;

public sealed class MockDeviceProvider : IDeviceProvider
{
    public const string DefaultDeviceId = "mock-01";

    public const string ScannerId = "mock-scanner";
    public const string PrinterId = "mock-printer";

    private readonly IReadOnlyList<DeviceAdapter> _devices;

    public MockDeviceProvider()
    {
        var paperSizes = PaperSizeCatalog.Mock();
        var names = paperSizes.Sizes.Select(size => size.Name).ToArray();
        var media = paperSizes.Sizes.Select(size => new MediaSize(size.WidthMm, size.HeightMm)).Distinct().ToArray();
        var feeder = new ScanSourceCapabilities("feeder", [150, 300], ["grayscale", "color"], names, paperSizes);
        var capabilities = new DeviceCapabilities(
            Dpi: feeder.Dpi,
            ColorModes: feeder.ColorModes,
            PaperSources: [feeder.PaperSource, "duplex"],
            PageSizes: names,
            Formats: ["jpeg"],
            PaperTrays: ["byPassTray", "tray-1"],
            MaxPages: MockWorksheet.MaxPages,
            MockScanScenarios: RequestValidation.AllowedScanScenarios,
            MockPrintScenarios: RequestValidation.AllowedPrintScenarios,
            ScanSources: [feeder, feeder with { PaperSource = "duplex" }],
            ScanControls: new(new(1, MockWorksheet.MaxPages)),
            JpegQualityRange: new(1, 100),
            PrintOptions: new(media, ["none", "fit"], new(1, 99),
                [false, true], [true, false], new(-10, 10), ["longEdge", "shortEdge"]),
            ScanPaperSizes: paperSizes, PrintPaperSizes: paperSizes);

        var scanner = new MockScannerAdapter(capabilities);
        var printer = new MockPrinterAdapter(capabilities);
        var tracker = printer.Tracker;

        _devices = [
            new(DefaultDeviceId, "模拟复合机", "online", true, capabilities,
                scanner, printer, ConnectionType: "virtual")
            {
                MockState = new MockDeviceState(FeederHasPaper: true, AcceptingJobs: true,
                    Trays: [new("tray-1", "Tray 1", true, 200, 550), new("byPassTray", "Bypass", true, null, 100)],
                    Supplies: [new("Black", 80)], QueueDepth: 0),
                PrintTracker = tracker
            },
            new(ScannerId, "模拟 ADF 扫描仪", "online", true,
                capabilities with { PaperTrays = [], MockPrintScenarios = null, PrintOptions = null, PrintPaperSizes = null },
                scanner, null, ConnectionType: "virtual")
            {
                MockState = new MockDeviceState(FeederHasPaper: true)
            },
            new(PrinterId, "模拟彩色打印机", "online", true,
                capabilities with
                {
                    Dpi = [], ColorModes = [], PaperSources = [], PageSizes = [], Formats = [],
                    MaxPages = 0, ScanControls = null, MockScanScenarios = null, JpegQualityRange = null, ScanSources = null, ScanPaperSizes = null,
                },
                null, printer, ConnectionType: "virtual")
            {
                MockState = new MockDeviceState(AcceptingJobs: true,
                    Trays: [new("tray-1", "Tray 1", true, 100, 550)], Supplies: [new("Cyan", null)], QueueDepth: 0),
                PrintTracker = tracker
            },
        ];
    }

    public IReadOnlyList<DeviceAdapter> Discover() => _devices;

    public DeviceAdapter? Find(string deviceId) =>
        _devices.FirstOrDefault(device => device.DeviceId == deviceId);
}

internal sealed class MockScannerAdapter(DeviceCapabilities capabilities) : IScannerAdapter
{
    private const int PageDelayMs = 220;

    public void Validate(JsonElement request) => _ = RequestValidation.GetScanOptions(request, capabilities);

    public async IAsyncEnumerable<byte[]> ScanAsync(
        JsonElement request,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var options = RequestValidation.GetScanOptions(request, capabilities);
        for (var sequence = 1; sequence <= options.MockPages; sequence++)
        {
            if (sequence == options.MockFaultPage && options.MockScenario is "jam")
            {
                throw new JobException(409, JobErrorCodes.DevicePaperJam, "Mock scanner paper jam.");
            }

            if (sequence == options.MockFaultPage && options.MockScenario is "offline")
            {
                throw new JobException(409, JobErrorCodes.DeviceOffline, "Mock scanner is offline.");
            }

            await Task.Delay(PageDelayMs, cancellationToken).ConfigureAwait(false);
            yield return MockScanImageGenerator.CreateJpeg(
                sequence,
                options.MockPages,
                options.Dpi,
                options.ColorMode,
                options.JpegQuality,
                options.PageSize);
        }
    }
}

internal sealed class MockPrinterAdapter(DeviceCapabilities capabilities) : ITrackedPrinterAdapter
{
    internal MockPrintJobTracker Tracker { get; } = new();

    public void Validate(JsonElement request) => _ = RequestValidation.GetPrintOptions(request, capabilities);

    public Task PrintAsync(JsonElement request, string pdfPath, Func<string, Task> pauseAsync, CancellationToken cancellationToken) =>
        PrintAsync(request, pdfPath, pauseAsync, NullProgress.Instance, cancellationToken);

    public Task PrintAsync(
        JsonElement request,
        string pdfPath,
        Func<string, Task> pauseAsync,
        IProgress<JobProgress> progress,
        CancellationToken cancellationToken) =>
        PrintCoreAsync(request, pdfPath, pauseAsync, progress, cancellationToken, null);

    public Task PrintAsync(
        JsonElement request,
        string pdfPath,
        Func<string, Task> pauseAsync,
        IProgress<JobProgress> progress,
        CancellationToken cancellationToken,
        PrintExecutionContext tracking) =>
        PrintCoreAsync(request, pdfPath, pauseAsync, progress, cancellationToken, tracking);

    private async Task PrintCoreAsync(
        JsonElement request,
        string pdfPath,
        Func<string, Task> pauseAsync,
        IProgress<JobProgress> progress,
        CancellationToken cancellationToken,
        PrintExecutionContext? tracking)
    {
        _ = pdfPath;
        var options = RequestValidation.GetPrintOptions(request, capabilities);
        if (options.MockScenario is "offline")
        {
            throw new JobException(409, JobErrorCodes.DeviceOffline, "Mock printer is offline.");
        }

        if (options.MockScenario is "unknown")
        {
            throw new JobException(409, JobErrorCodes.PrintOutcomeUnknown, "Mock print outcome is unknown.");
        }

        progress.Report(new(JobProgressStages.Submitting, 0, null));
        await Task.Delay(30 * options.Copies, cancellationToken).ConfigureAwait(false);
        if (options.MockScenario is "outOfPaper")
        {
            await pauseAsync(JobErrorCodes.DeviceOutOfPaper).ConfigureAwait(false);
        }
        if (tracking is not null)
            tracking.Observation = Tracker.Complete(tracking.JobId);
        progress.Report(new(JobProgressStages.Submitted, 0, null));
    }
}

internal sealed class MockPrintJobTracker : IPrintJobTracker
{
    private readonly object _gate = new();
    private readonly Dictionary<string, NativeJobObservation> _jobs = new(StringComparer.Ordinal);

    internal NativeJobObservation Complete(string jobId)
    {
        NativeJobObservation observation;
        lock (_gate)
        {
            var id = jobId;
            observation = new NativeJobObservation(
                PrintJobSources.Mock,
                id,
                PrintJobIdentity.DocumentName(jobId),
                PrintTrackingStates.Completed,
                [],
                null,
                null,
                null,
                null,
                DateTimeOffset.UtcNow,
                Live: true);
            _jobs[id] = observation;
        }
        return observation;
    }

    public Task<NativeJobObservation?> QueryAsync(
        PrintJobBinding binding, DeviceAdapter? device, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            if (binding.ExternalJobId is null || !_jobs.TryGetValue(binding.ExternalJobId, out var observation))
                return Task.FromResult<NativeJobObservation?>(null);
            if (!string.Equals(observation.Binding, binding.Binding, StringComparison.Ordinal))
                return Task.FromResult<NativeJobObservation?>(null);
            return Task.FromResult<NativeJobObservation?>(observation with { ObservedAt = DateTimeOffset.UtcNow, Live = true });
        }
    }
}
