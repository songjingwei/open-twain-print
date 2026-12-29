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
        Assert.Equal(new[] { "A4" }, caps.PageSizes);
        Assert.Equal("fallback", caps.ScanPaperSizes!.Source);
        Assert.Empty(caps.ScanPaperSizes.CustomRanges);
        Assert.Equal("device.capabilityMismatch", Assert.Throws<JobException>(() => adapter.Validate(
            Request("scanner", dimensions: new { widthMm = 210, heightMm = 297 }))).Code);
        Assert.Equal(new CapabilityRange(1, 100), caps.JpegQualityRange);
        Assert.Equal("device.capabilityMismatch", Assert.Throws<JobException>(() => adapter.Validate(Request("scanner", size: "A5"))).Code);
        Assert.Equal("device.capabilityMismatch", Assert.Throws<JobException>(() => adapter.Validate(Request("scanner", size: "A3"))).Code);
        Assert.Equal("device.capabilityMismatch", Assert.Throws<JobException>(() => adapter.Validate(Request("scanner", "duplex"))).Code);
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

    [Theory]
    [InlineData("flatbed", "A5", PaperSource.Flatbed)]
    [InlineData("duplex", "A3", PaperSource.Duplex)]
    [InlineData("duplex", "Letter", PaperSource.Duplex)]
    [InlineData("flatbed", "custom", PaperSource.Flatbed)]
    public async Task PaperSizesAndDuplex_AreValidatedAndAppliedPerSource(string source, string size, PaperSource expected)
    {
        static PerSourceCaps Source(PageSize area, int dpi) => new()
        {
            PageSizeCaps = new() { ScanArea = area }, DpiCaps = new() { Values = [dpi] },
            BitDepthCaps = new() { SupportsColor = true },
        };
        var caps = new ScanCaps
        {
            PaperSourceCaps = new() { SupportsFlatbed = true, SupportsFeeder = true, SupportsDuplex = true },
            FlatbedCaps = Source(PageSize.A5, 150), FeederCaps = Source(PageSize.A4, 300),
            DuplexCaps = Source(PageSize.A3, 150),
        };
        ScanOptions? used = null;
        async IAsyncEnumerable<IScannerPage> Scan(ScanOptions options, [EnumeratorCancellation] CancellationToken token)
        {
            used = options;
            await Task.Yield();
            token.ThrowIfCancellationRequested();
            yield return new FakePage();
        }
        var adapter = new Naps2ScannerAdapter(new FakeBackend { Scan = Scan }, new DiscoveredScanner(
            new ScanDevice(Driver.Escl, "scanner", "Scanner"), caps));
        var sources = adapter.Capabilities.ScanSources!;
        Assert.Contains("A5", sources[0].PageSizes!);
        Assert.DoesNotContain("A4", sources[0].PageSizes!);
        Assert.Contains("A4", sources[1].PageSizes!);
        Assert.DoesNotContain("Letter", sources[1].PageSizes!);
        foreach (var preset in new[] { "A3", "A4", "A5", "Letter", "Legal", "B4", "B5" })
            Assert.Contains(preset, sources[2].PageSizes!);
        Assert.All(sources, s => Assert.Equal(s.PageSizes, s.PaperSizes!.Sizes.Select(p => p.Name)));
        Assert.Equal(new CustomPaperSizeRange(148, 210), Assert.Single(sources[0].PaperSizes!.CustomRanges));
        Assert.Equal(3, adapter.Capabilities.ScanPaperSizes!.CustomRanges.Length);
        Assert.Equal("naps2ScanArea", adapter.Capabilities.ScanPaperSizes.Source);
        Assert.Contains("A3", adapter.Capabilities.PageSizes);
        foreach (var invalid in new[] { Request("scanner"), Request("scanner", "feeder", 300, size: "A3"),
                     Request("scanner", "duplex", 300), Request("scanner", "duplex", size: "Unknown"),
                     Request("scanner", dimensions: new { widthMm = 148.01, heightMm = 210 }) })
            Assert.Equal("device.capabilityMismatch", Assert.Throws<JobException>(() => adapter.Validate(invalid)).Code);
        var dimensions = size == "custom" ? new { widthMm = 125.5, heightMm = 175.25 } : null;
        await using var pages = adapter.ScanAsync(Request("scanner", source, size: size, dimensions: dimensions), CancellationToken.None).GetAsyncEnumerator();
        Assert.True(await pages.MoveNextAsync());
        Assert.Equal(expected, used!.PaperSource);
        Assert.Equal(size switch
        {
            "A3" => PageSize.A3, "A5" => PageSize.A5, "Letter" => PageSize.Letter,
            _ => new PageSize(125.5m, 175.25m, PageSizeUnit.Millimetre),
        }, used.PageSize);
        Assert.False(used.MaxQuality);
    }

    [Fact]
    public void CustomOnlySourceAndFixedSource_KeepSeparateLimits()
    {
        static PerSourceCaps Source(PageSize area, bool custom) => new()
        {
            PageSizeCaps = new() { ScanArea = area, SupportsCustomPageSize = custom },
            DpiCaps = new() { Values = [150] }, BitDepthCaps = new() { SupportsColor = true },
        };
        var caps = new ScanCaps
        {
            FlatbedCaps = Source(new PageSize(40, 60, PageSizeUnit.Millimetre), true),
            FeederCaps = Source(new PageSize(209, 296, PageSizeUnit.Millimetre), false),
            DuplexCaps = Source(new PageSize(80, 30, PageSizeUnit.Millimetre), true),
        };
        var adapter = new Naps2ScannerAdapter(new FakeBackend(), new DiscoveredScanner(
            new ScanDevice(Driver.Wia, "scanner", "Scanner"), caps));
        var sources = adapter.Capabilities.ScanSources!;
        Assert.Empty(sources[0].PageSizes!);
        Assert.Equal(new CustomPaperSizeRange(40, 60), Assert.Single(sources[0].PaperSizes!.CustomRanges));
        Assert.Empty(sources[1].PaperSizes!.CustomRanges);
        Assert.Contains("A4", sources[1].PageSizes!);
        Assert.Equal(2, adapter.Capabilities.ScanPaperSizes!.CustomRanges.Length);
        Assert.DoesNotContain(new CustomPaperSizeRange(80, 60), adapter.Capabilities.ScanPaperSizes.CustomRanges);
        adapter.Validate(Request("scanner", dimensions: new { widthMm = 40, heightMm = 60 }));
        adapter.Validate(Request("scanner", "feeder"));
        Assert.Equal("device.capabilityMismatch", Assert.Throws<JobException>(() => adapter.Validate(
            Request("scanner", "feeder", dimensions: new { widthMm = 40, heightMm = 60 }))).Code);
        Assert.Equal("validation.invalidRequest", Assert.Throws<JobException>(() => adapter.Validate(
            Request("scanner", dimensions: new { widthMm = 1e-100, heightMm = 60 }))).Code);
        var rangeJson = JsonSerializer.SerializeToElement(sources[0].PaperSizes!.CustomRanges[0]);
        Assert.Equal(2, rangeJson.EnumerateObject().Count());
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

    [Theory]
    [InlineData(Driver.Escl, "color", BitDepth.Color, false)]
    [InlineData(Driver.Escl, "grayscale", BitDepth.Grayscale, false)]
    [InlineData(Driver.Escl, "blackWhite", BitDepth.BlackAndWhite, true)]
    [InlineData(Driver.Wia, "color", BitDepth.Color, true)]
    [InlineData(Driver.Wia, "grayscale", BitDepth.Grayscale, true)]
    [InlineData(Driver.Twain, "color", BitDepth.Color, true)]
    [InlineData(Driver.Twain, "grayscale", BitDepth.Grayscale, true)]
    public async Task Adapter_PreservesBitDepthAndJpegQualityWhenChoosingTransferFormat(
        Driver driver, string mode, BitDepth depth, bool maxQuality)
    {
        var page = new FakePage();
        ScanOptions? used = null;
        async IAsyncEnumerable<IScannerPage> Scan(ScanOptions options, [EnumeratorCancellation] CancellationToken token)
        {
            used = options;
            await Task.Yield();
            token.ThrowIfCancellationRequested();
            yield return page;
        }

        var adapter = new Naps2ScannerAdapter(new FakeBackend { Scan = Scan }, Scanner(driver));
        var request = JsonSerializer.SerializeToElement(new
        {
            options = new
            {
                paperSource = mode == "color" ? "flatbed" : "feeder", dpi = mode == "color" ? 150 : 300,
                colorMode = mode, pageSize = new { name = "A4" }, format = "jpeg", jpegQuality = 73,
            },
        });
        await using var pages = adapter.ScanAsync(request, CancellationToken.None).GetAsyncEnumerator();
        Assert.True(await pages.MoveNextAsync());
        Assert.NotNull(used);
        Assert.Equal(driver, used.Driver);
        Assert.Equal(depth, used.BitDepth);
        Assert.Equal(maxQuality, used.MaxQuality);
        Assert.Equal(73, used.Quality);
        Assert.Equal(73, page.Quality);
    }

    [Fact]
    public async Task ScanControls_ApplyFiltersAndStopAtSavedImageLimit()
    {
        var released = false;
        async IAsyncEnumerable<IScannerPage> Scan(ScanOptions settings, [EnumeratorCancellation] CancellationToken token)
        {
            Assert.Equal(-200, settings.Brightness);
            Assert.Equal(125, settings.Contrast);
            Assert.True(settings.BrightnessContrastAfterScan && settings.AutoDeskew && settings.AutoCrop && settings.ExcludeBlankPages);
            try
            {
                await Task.Yield();
                token.ThrowIfCancellationRequested();
                yield return new FakePage();
                throw new InvalidOperationException("Requested another image after reaching the limit");
            }
            finally { released = true; }
        }
        var adapter = new Naps2ScannerAdapter(new FakeBackend { Scan = Scan }, Scanner(Driver.Escl));
        JsonElement Options(int pageLimit, int brightness = -200) => JsonSerializer.SerializeToElement(new
        {
            deviceId = "scanner", options = new { paperSource = "feeder", dpi = 300, colorMode = "grayscale",
                pageSize = new { name = "A4" }, format = "jpeg", brightness, contrast = 125,
                autoDeskew = true, autoCrop = true, skipBlankPages = true, pageLimit }
        });
        Assert.Throws<JobException>(() => adapter.Validate(Options(0)));
        Assert.Throws<JobException>(() => adapter.Validate(Options(1001)));
        Assert.Throws<JobException>(() => adapter.Validate(Options(1, -1001)));
        var count = 0;
        await foreach (var _ in adapter.ScanAsync(Options(1), CancellationToken.None)) count++;
        Assert.Equal(1, count);
        Assert.True(released);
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

    private static JsonElement Request(string id, string source = "flatbed", int dpi = 150, string mode = "color", string size = "A4", object? dimensions = null) =>
        JsonSerializer.SerializeToElement(new { deviceId = id, options = new
        {
            dpi, colorMode = mode, paperSource = source, pageSize = dimensions ?? new { name = size }, format = "jpeg",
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
