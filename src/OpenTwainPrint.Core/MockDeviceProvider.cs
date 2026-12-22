using System.Text.Json;

namespace OpenTwainPrint.Core;

public sealed class MockDeviceProvider : IDeviceProvider
{
    public const string DefaultDeviceId = "mock-01";

    private readonly DeviceAdapter _device;

    public MockDeviceProvider()
    {
        var capabilities = new DeviceCapabilities(
            Dpi: [150, 300],
            ColorModes: ["grayscale", "color"],
            PaperSources: ["feeder"],
            PageSizes: ["A4"],
            Formats: ["jpeg"],
            PaperTrays: ["byPassTray"],
            MaxPages: 50,
            MockScanScenarios: MockRequestValidation.AllowedScanScenarios,
            MockPrintScenarios: MockRequestValidation.AllowedPrintScenarios);

        _device = new DeviceAdapter(
            DefaultDeviceId,
            "模拟复合机",
            "online",
            Mock: true,
            capabilities,
            new MockScannerAdapter(),
            new MockPrinterAdapter());
    }

    public IReadOnlyList<DeviceAdapter> Discover() => [_device];

    public DeviceAdapter? Find(string deviceId) =>
        string.Equals(deviceId, DefaultDeviceId, StringComparison.Ordinal) ? _device : null;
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
