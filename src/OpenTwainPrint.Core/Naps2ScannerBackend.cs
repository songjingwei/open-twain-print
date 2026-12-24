using System.Runtime.CompilerServices;
using Microsoft.Extensions.Logging;
using NAPS2.Images;
using NAPS2.Images.Gdi;
using NAPS2.Images.Skia;
using NAPS2.Scan;

namespace OpenTwainPrint.Core;

internal sealed class Naps2ScannerBackend(ILogger logger) : IScannerBackend
{
    private readonly EsclPaperSizeReader _esclSizes = new();

    public async Task<IReadOnlyList<DiscoveredScanner>> DiscoverAsync(Driver driver)
    {
        using var context = CreateContext(driver);
        var controller = new ScanController(context);
        var options = new ScanOptions { Driver = driver, EsclOptions = new() { SearchTimeout = 1500 } };
        var devices = await controller.GetDeviceList(options).ConfigureAwait(false);
        var scanners = new List<Task<DiscoveredScanner>>();
        using var capabilityBudget = new CancellationTokenSource(TimeSpan.FromSeconds(2));
        foreach (var device in devices.DistinctBy(device => device.ID, StringComparer.Ordinal))
        {
            var sizes = driver == Driver.Escl && !capabilityBudget.IsCancellationRequested
                ? _esclSizes.ReadAsync(device, capabilityBudget.Token) : null;
            ScanCaps? capabilities = null;
            if (!capabilityBudget.IsCancellationRequested)
            {
                try
                {
                    options.Device = device;
                    capabilities = await controller.GetCaps(options, capabilityBudget.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (capabilityBudget.IsCancellationRequested)
                {
                }
                catch (Exception ex)
                {
                    logger.LogDebug(ex, "Could not read {Driver} scanner capabilities", driver);
                }
            }
            scanners.Add(CombineAsync(device, capabilities, sizes));
        }
        return await Task.WhenAll(scanners).ConfigureAwait(false);

        static async Task<DiscoveredScanner> CombineAsync(ScanDevice device, ScanCaps? caps,
            Task<Dictionary<PaperSource, CustomPaperSizeRange>>? sizes) =>
            new(device, caps, sizes is null ? null : await sizes.ConfigureAwait(false));
    }

    public async IAsyncEnumerable<IScannerPage> ScanAsync(ScanOptions options,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using var context = CreateContext(options.Driver);
        using var stopping = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var controller = new ScanController(context);
        await using var images = controller.Scan(options, stopping.Token).GetAsyncEnumerator();
        var finished = false;
        try
        {
            while (true)
            {
                try
                {
                    if (!await images.MoveNextAsync().ConfigureAwait(false))
                    {
                        finished = true;
                        break;
                    }
                }
                catch
                {
                    finished = true;
                    throw;
                }
                yield return new Naps2Page(images.Current);
            }
        }
        finally
        {
            if (!finished)
            {
                // NAPS2 pushes images asynchronously. Cancel and release buffered images before disposing the context.
                await stopping.CancelAsync().ConfigureAwait(false);
                try
                {
                    while (await images.MoveNextAsync().ConfigureAwait(false))
                    {
                        images.Current.Dispose();
                    }
                }
                catch (Exception ex)
                {
                    logger.LogDebug(ex, "Scanner stopped while releasing remaining images");
                }
            }
        }
    }

    private ScanningContext CreateContext(Driver driver)
    {
        if (OperatingSystem.IsWindowsVersionAtLeast(7))
        {
            var context = new ScanningContext(new GdiImageContext()) { Logger = logger };
            try
            {
                if (driver == Driver.Twain)
                {
                    context.SetUpWin32Worker();
                }
                return context;
            }
            catch
            {
                context.Dispose();
                throw;
            }
        }

        if (OperatingSystem.IsMacOS())
        {
            return new ScanningContext(new SkiaImageContext()) { Logger = logger };
        }

        throw new PlatformNotSupportedException("Scanner backend is supported on Windows and macOS.");
    }

    private sealed class Naps2Page(ProcessedImage image) : IScannerPage
    {
        public byte[] EncodeJpeg(int quality)
        {
            using var rendered = image.Render();
            using var jpeg = rendered.SaveToMemoryStream(ImageFileFormat.Jpeg, new ImageSaveOptions { Quality = quality });
            return jpeg.ToArray();
        }

        public void Dispose() => image.Dispose();
    }
}
