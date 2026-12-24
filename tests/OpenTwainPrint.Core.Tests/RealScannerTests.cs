using System.Runtime.CompilerServices;
using System.Text.Json;
using NAPS2.Images;
using NAPS2.Scan;
using NAPS2.Scan.Exceptions;
using OpenTwainPrint.Agent;
using Xunit;

namespace OpenTwainPrint.Core.Tests;

public sealed class RealScannerTests
{
    [Fact]
    public async Task Discovery_IsolatesProtocolsAndReusesSlowOperation()
    {
        var slow = new TaskCompletionSource<IReadOnlyList<DiscoveredScanner>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var twainCalls = 0;
        var wia = Scanner(Driver.Wia);
        var escl = Scanner(Driver.Escl);
        var failEscl = true;
        var failures = new List<string>();
        var backend = new FakeBackend
        {
            Discover = driver => driver switch
            {
                Driver.Twain => CountTwain(),
                Driver.Wia => Task.FromResult<IReadOnlyList<DiscoveredScanner>>([wia, wia]),
                _ when failEscl => throw new InvalidOperationException("eSCL unavailable"),
                _ => Task.FromResult<IReadOnlyList<DiscoveredScanner>>([escl]),
            },
        };
        Task<IReadOnlyList<DiscoveredScanner>> CountTwain()
        {
            Interlocked.Increment(ref twainCalls);
            return slow.Task;
        }
        var provider = new WindowsScannerProvider(backend, TimeSpan.FromMilliseconds(400), (protocol, _) => failures.Add(protocol));
        var limit = TimeSpan.FromSeconds(5);
        try
        {
            var current = await Task.Run(provider.Discover).WaitAsync(limit);
            var first = Assert.Single(current);
            Assert.Equal("wia", first.Protocol);
            Assert.Equal("escl", Assert.Single(failures));
            Assert.Equal(1, Volatile.Read(ref twainCalls));

            failEscl = false;
            var next = await Task.Run(provider.Discover).WaitAsync(limit);
            Assert.Equal(new[] { "wia", "escl" }, next.Select(device => device.Protocol));
            Assert.Equal(first.DeviceId, next[0].DeviceId);
            Assert.NotEqual(next[0].DeviceId, next[1].DeviceId);
            Assert.Equal("network", next[1].ConnectionType);
            Assert.Equal(1, Volatile.Read(ref twainCalls));
        }
        finally
        {
            slow.TrySetResult([Scanner(Driver.Twain)]);
        }
        using var timeout = new CancellationTokenSource(limit);
        while (provider.Discover().Count != 3)
        {
            await Task.Delay(10, timeout.Token);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void UnknownCapabilities_KeepScannerVisibleWithNoValidSettings(bool emptyCaps)
    {
        var device = new ScanDevice(Driver.Wia, "same-id", "Scanner");
        var backend = new FakeBackend { Discover = _ => Task.FromResult<IReadOnlyList<DiscoveredScanner>>(
            [new DiscoveredScanner(device, emptyCaps ? new ScanCaps() : null)]) };
        var provider = new WindowsScannerProvider(backend, TimeSpan.FromSeconds(2));
        var scanner = Assert.Single(provider.Discover(), entry => entry.Protocol == "wia");
        Assert.NotNull(scanner.Scanner);
        Assert.Empty(scanner.Capabilities.ScanSources!);
        Assert.Empty(scanner.Capabilities.PaperSources);
        Assert.Empty(scanner.Capabilities.Dpi);
        Assert.Empty(scanner.Capabilities.ColorModes);
        Assert.True(GrantAccess(scan: true).CanSee(scanner));
        Assert.False(GrantAccess(scan: false).CanSee(scanner));
        Assert.Equal("device.capabilityMismatch", Assert.Throws<JobException>(() => scanner.Scanner.Validate(Request(scanner.DeviceId))).Code);
    }

    [Fact]
    public void Capabilities_ExposePerSourceOptionsAndRejectCrossSourceOrUntrustedSettings()
    {
        var adapter = new Naps2ScannerAdapter(new FakeBackend(), Scanner(Driver.Escl));
        var caps = adapter.Capabilities;
        Assert.Equal(new[] { 150, 300 }, caps.Dpi);
        Assert.Collection(caps.ScanSources!,
            flatbed =>
            {
                Assert.Equal("flatbed", flatbed.PaperSource);
                Assert.Equal(new[] { 150 }, flatbed.Dpi);
                Assert.Equal(new[] { "color" }, flatbed.ColorModes);
            },
            feeder =>
            {
                Assert.Equal("feeder", feeder.PaperSource);
                Assert.Equal(new[] { 300 }, feeder.Dpi);
                Assert.Equal(new[] { "grayscale", "blackWhite" }, feeder.ColorModes);
            });
        adapter.Validate(Request("scanner"));
        adapter.Validate(Request("scanner", "feeder", 300, "blackWhite"));
        Assert.Equal("device.capabilityMismatch", Assert.Throws<JobException>(() =>
            adapter.Validate(Request("scanner", "feeder", 150, "color"))).Code);
        Assert.Equal("device.capabilityMismatch", Assert.Throws<JobException>(() =>
            adapter.Validate(Request("scanner", "flatbed", 150, "blackWhite"))).Code);
        foreach (var extra in new[] { ",\"connectionUri\":\"http://127.0.0.1\"", ",\"mockPages\":1", ",\"jpegQuality\":101" })
        {
            using var request = JsonDocument.Parse(Request("scanner").GetRawText().Replace("\"format\":\"jpeg\"", "\"format\":\"jpeg\"" + extra));
            Assert.Equal("validation.invalidRequest", Assert.Throws<JobException>(() => adapter.Validate(request.RootElement)).Code);
        }
    }

    [Fact]
    public void ContinuousDpi_OffersCommonSettingsAndKeepsOneWhenNoneAreCommon()
    {
        static int[] GetDpi(DpiCaps dpi) => new Naps2ScannerAdapter(new FakeBackend(), new DiscoveredScanner(
            new ScanDevice(Driver.Wia, "scanner", "Scanner"), new ScanCaps
            {
                FlatbedCaps = new() { DpiCaps = dpi, BitDepthCaps = new() { SupportsColor = true } },
            })).Capabilities.Dpi;

        Assert.Equal(new[] { 75, 100, 150, 200, 300, 400, 600 }, GetDpi(DpiCaps.ForRange(75, 600, 1)));
        Assert.Equal(new[] { 75 }, GetDpi(new DpiCaps { Values = [50, .. Enumerable.Range(75, 16), 601] }));
    }

    [Fact]
    public async Task ScanJob_StreamsPageBeforeJamAndReleasesFakePage()
    {
        var allowJam = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var image = new FakePage();
        ScanOptions? used = null;
        async IAsyncEnumerable<IScannerPage> Scan(ScanOptions options, [EnumeratorCancellation] CancellationToken token)
        {
            used = options;
            yield return image;
            await allowJam.Task.WaitAsync(token);
            throw new DevicePaperJamException();
        }
        var backend = new FakeBackend { Scan = Scan };
        await WithJobAsync(backend, async (service, job) =>
        {
            await WaitForAsync(() => service.Pages(job.JobId).Length == 1);
            Assert.Equal("running", service.Get("scan", job.JobId).Status);
            var page = Assert.Single(service.Pages(job.JobId));
            var jpeg = service.ReadPage(job.JobId, page.PageId);
            Assert.Equal(new byte[] { 0xff, 0xd8 }, jpeg[..2]);
            Assert.True(image.Disposed);
            Assert.Equal(85, image.Quality);
            Assert.NotNull(used);
            Assert.Equal(Driver.Wia, used.Driver);
            Assert.Equal("same-id", used.Device!.ID);
            Assert.Equal(PaperSource.Flatbed, used.PaperSource);
            Assert.Equal(BitDepth.Color, used.BitDepth);
            Assert.Equal(150, used.Dpi);
            Assert.Equal(PageSize.A4, used.PageSize);
            Assert.False(used.UseNativeUI);
            allowJam.SetResult();
            await WaitForAsync(() => service.Get("scan", job.JobId).Status == "failed");
            Assert.Equal(JobErrorCodes.DevicePaperJam, service.Get("scan", job.JobId).ErrorCode);
            Assert.Single(service.Pages(job.JobId));
        });
    }

    [Fact]
    public async Task CancelledJob_CancelsBackendAndReleasesItsEnumerator()
    {
        var scanning = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var released = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        async IAsyncEnumerable<IScannerPage> Scan(ScanOptions _, [EnumeratorCancellation] CancellationToken token)
        {
            try
            {
                yield return new FakePage();
                scanning.TrySetResult();
                await Task.Delay(Timeout.InfiniteTimeSpan, token);
            }
            finally
            {
                released.TrySetResult();
            }
        }
        await WithJobAsync(new FakeBackend { Scan = Scan }, async (service, job) =>
        {
            await scanning.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal("cancelled", service.Cancel("scan", job.JobId).Status);
            await released.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Single(service.Pages(job.JobId));
        });
    }

    [Fact]
    public void ErrorMapping_ReusesPublicCodes()
    {
        Assert.Equal(JobErrorCodes.DeviceOffline, Naps2ScannerAdapter.MapScanError(new DeviceOfflineException()).Code);
        Assert.Equal(JobErrorCodes.DeviceBusy, Naps2ScannerAdapter.MapScanError(new DeviceBusyException()).Code);
        Assert.Equal(JobErrorCodes.DeviceOutOfPaper, Naps2ScannerAdapter.MapScanError(new DeviceFeederEmptyException()).Code);
        Assert.Equal("device.capabilityMismatch", Naps2ScannerAdapter.MapScanError(new NoFeederSupportException()).Code);
        Assert.Equal(JobErrorCodes.ScanFailed, Naps2ScannerAdapter.MapScanError(new InvalidOperationException()).Code);
    }

    private static async Task WithJobAsync(FakeBackend backend, Func<JobService, Job, Task> verify)
    {
        var dir = Directory.CreateTempSubdirectory("otp-scan-").FullName;
        using var stopping = new CancellationTokenSource();
        var worker = Task.CompletedTask;
        try
        {
            var provider = new WindowsScannerProvider(backend, TimeSpan.FromSeconds(2));
            var catalog = new DeviceCatalog([new MockDeviceProvider(), provider]);
            var scanner = Assert.Single(catalog.Discover(), device => device.Protocol == "wia");
            var service = new JobService(dir, catalog);
            var job = service.Submit("scan", "physical-scan-test", Request(scanner.DeviceId), null);
            worker = service.RunAsync(stopping.Token);
            await verify(service, job);
        }
        finally
        {
            await stopping.CancelAsync();
            try { await worker.WaitAsync(TimeSpan.FromSeconds(5)); }
            catch (OperationCanceledException) { }
            TestDataDirectory.Delete(dir);
        }
    }

    private static async Task WaitForAsync(Func<bool> ready)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        while (!ready()) await Task.Delay(15, timeout.Token);
    }

    private static Access GrantAccess(bool scan) => new(new Grant("test", scan, !scan), DateTime.MaxValue, CancellationToken.None);

    private static JsonElement Request(string id, string source = "flatbed", int dpi = 150, string mode = "color") =>
        JsonSerializer.SerializeToElement(new { deviceId = id, options = new
        {
            dpi, colorMode = mode, paperSource = source, pageSize = new { name = "A4" }, format = "jpeg",
        } });

    private static DiscoveredScanner Scanner(Driver driver) => new(new ScanDevice(driver, "same-id", "Test Scanner"), new ScanCaps
    {
        PaperSourceCaps = new() { SupportsFlatbed = true, SupportsFeeder = true },
        FlatbedCaps = new() { DpiCaps = new() { Values = [150] }, BitDepthCaps = new() { SupportsColor = true } },
        FeederCaps = new() { DpiCaps = new() { Values = [300] }, BitDepthCaps = new() { SupportsGrayscale = true, SupportsBlackAndWhite = true } },
    });

    private sealed class FakeBackend : IScannerBackend
    {
        public Func<Driver, Task<IReadOnlyList<DiscoveredScanner>>> Discover { get; init; } = driver =>
            Task.FromResult<IReadOnlyList<DiscoveredScanner>>(driver == Driver.Wia ? [Scanner(driver)] : []);
        public Func<ScanOptions, CancellationToken, IAsyncEnumerable<IScannerPage>> Scan { get; init; } =
            (_, _) => throw new InvalidOperationException("Scan must not be called");
        public Task<IReadOnlyList<DiscoveredScanner>> DiscoverAsync(Driver driver) => Discover(driver);
        public IAsyncEnumerable<IScannerPage> ScanAsync(ScanOptions options, CancellationToken cancellationToken) =>
            Scan(options, cancellationToken);
    }

    private sealed class FakePage : IScannerPage
    {
        public bool Disposed { get; private set; }
        public int Quality { get; private set; }
        public byte[] EncodeJpeg(int quality)
        {
            Quality = quality;
            return MockScanImageGenerator.CreateJpeg(1, 1, 150, "color", quality);
        }
        public void Dispose() => Disposed = true;
    }
}
