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
        var capabilities = new DeviceCapabilities(
            Dpi: [150, 300],
            ColorModes: ["grayscale", "color"],
            PaperSources: ["feeder"],
            PageSizes: ["A4"],
            Formats: ["jpeg"],
            PaperTrays: ["byPassTray"],
            MaxPages: MockWorksheet.MaxPages,
            MockScanScenarios: MockRequestValidation.AllowedScanScenarios,
            MockPrintScenarios: MockRequestValidation.AllowedPrintScenarios);

        _devices = [
            new(DefaultDeviceId, "模拟复合机", "online", true, capabilities,
                new MockScannerAdapter(), new MockPrinterAdapter(), ConnectionType: "virtual"),
            new(ScannerId, "模拟 ADF 扫描仪", "online", true,
                capabilities with { PaperTrays = [], MockPrintScenarios = null },
                new MockScannerAdapter(), null, ConnectionType: "virtual"),
            new(PrinterId, "模拟彩色打印机", "online", true,
                capabilities with
                {
                    Dpi = [], ColorModes = [], PaperSources = [], PageSizes = [], Formats = [],
                    MaxPages = 0, MockScanScenarios = null,
                },
                null, new MockPrinterAdapter(), ConnectionType: "virtual"),
        ];
    }

    public IReadOnlyList<DeviceAdapter> Discover() => _devices;

    public DeviceAdapter? Find(string deviceId) =>
        _devices.FirstOrDefault(device => device.DeviceId == deviceId);
}

internal sealed class MockScannerAdapter : IScannerAdapter
{
    private const int PageDelayMs = 220;

    public void Validate(JsonElement request) => MockRequestValidation.ValidateScan(request);

    public async IAsyncEnumerable<byte[]> ScanAsync(
        JsonElement request,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var options = MockRequestValidation.GetScanOptions(request);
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
                options.JpegQuality);
        }
    }
}

internal sealed class MockPrinterAdapter : IPrinterAdapter
{
    public void Validate(JsonElement request) => MockRequestValidation.ValidatePrint(request);

    public async Task PrintAsync(
        JsonElement request,
        string pdfPath,
        Func<string, Task> pauseAsync,
        CancellationToken cancellationToken)
    {
        _ = pdfPath;
        var scenario = MockRequestValidation.GetPrintOptions(request).MockScenario;
        if (scenario is "offline")
        {
            throw new JobException(409, JobErrorCodes.DeviceOffline, "Mock printer is offline.");
        }

        if (scenario is "unknown")
        {
            throw new JobException(409, JobErrorCodes.PrintOutcomeUnknown, "Mock print outcome is unknown.");
        }

        await Task.Delay(30, cancellationToken).ConfigureAwait(false);
        if (scenario is "outOfPaper")
        {
            await pauseAsync(JobErrorCodes.DeviceOutOfPaper).ConfigureAwait(false);
        }
    }
}
