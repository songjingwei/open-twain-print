using System.Text.Json;
using OpenTwainPrint.Agent;
using Xunit;

namespace OpenTwainPrint.Core.Tests;

public sealed class DeviceDiscoveryTests
{
    [Fact]
    public void Catalog_RefreshesSnapshotAndIsolatesProviderFailures()
    {
        var mock = new MockDeviceProvider();
        var queue = WindowsPrintQueueProvider.MapQueue("Office Printer", "USB001", "Office Driver", 0, 0);
        IReadOnlyList<DeviceAdapter> inventory = [queue, queue with { Name = "Duplicate" }];
        var failing = new StubProvider(() => throw new InvalidOperationException("Provider unavailable"));
        var reporting = new List<IDeviceProvider>();
        var other = new StubProvider(() => inventory);
        var catalog = new DeviceCatalog([mock, failing, other], (provider, _) => reporting.Add(provider), mock.Discover());

        var initial = catalog.GetDevices();
        Assert.Equal(3, initial.Count);
        Assert.Null(catalog.Find(queue.DeviceId));
        Assert.Empty(reporting);

        var first = catalog.Discover();
        Assert.Equal(4, first.Count);
        Assert.Same(queue, catalog.Find(queue.DeviceId));
        Assert.Same(first, catalog.GetDevices());
        Assert.Equal(failing, Assert.Single(reporting));

        inventory = [queue with { Status = "offline" }];
        catalog.Discover();
        Assert.Equal("offline", catalog.Find(queue.DeviceId)!.Status);
        Assert.Equal("online", first.Single(device => device.DeviceId == queue.DeviceId).Status);

        inventory = [];
        Assert.Equal(3, catalog.Discover().Count);
        Assert.Null(catalog.Find(queue.DeviceId));
        Assert.NotNull(catalog.Find(MockDeviceProvider.DefaultDeviceId));
    }

    [Fact]
    public async Task SlowWindowsDiscovery_DoesNotBlockSnapshotReadsOrDuplicateNativeCalls()
    {
        var mock = new MockDeviceProvider();
        var queue = WindowsPrintQueueProvider.MapQueue("Slow Queue", null, null, 0, 0);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var release = new ManualResetEventSlim();
        var nativeCalls = 0;
        var windows = new WindowsPrintQueueProvider(() =>
        {
            Interlocked.Increment(ref nativeCalls);
            started.TrySetResult();
            release.Wait();
            return [queue];
        }, TimeSpan.FromMilliseconds(100));
        var catalog = new DeviceCatalog([mock, windows], initialDevices: mock.Discover());
        var limit = TimeSpan.FromSeconds(5);
        var first = Task.Run(catalog.Discover);
        try
        {
            await started.Task.WaitAsync(limit);
            var initial = await Task.Run(catalog.GetDevices).WaitAsync(limit);
            Assert.Equal(3, initial.Count);
            Assert.NotNull(await Task.Run(() => catalog.Find(MockDeviceProvider.DefaultDeviceId)).WaitAsync(limit));

            var refreshes = Enumerable.Range(0, 8).Select(_ => Task.Run(catalog.Discover)).ToArray();
            var snapshots = await Task.WhenAll(refreshes.Append(first)).WaitAsync(limit);
            Assert.All(snapshots, snapshot => Assert.Equal(3, snapshot.Count));
            Assert.Equal(1, Volatile.Read(ref nativeCalls));
        }
        finally
        {
            release.Set();
        }

        using var timeout = new CancellationTokenSource(limit);
        while (catalog.Discover().Count == 3)
        {
            await Task.Delay(10, timeout.Token);
        }
        Assert.Same(queue, catalog.Find(queue.DeviceId));
        Assert.Equal(1, Volatile.Read(ref nativeCalls));
    }

    [Theory]
    [InlineData("USB001", 0u, 0u, "usb", null, "online")]
    [InlineData("WSD-queue", 0u, 0x480u, "network", "wsd", "offline")]
    [InlineData("ipps://printer.example/ipp/print", 0u, 0x400u, "network", "ipps", "busy")]
    [InlineData("PORTPROMPT:", 0u, 0x10u, "virtual", null, "error")]
    [InlineData("Other port", 0x10u, 0u, "network", null, "online")]
    [InlineData(null, 0x400u, 0u, "unknown", null, "offline")]
    public void QueueMapping_UsesStableIdentityAndReportsKnownMetadata(
        string? port, uint attributes, uint spoolerStatus, string connection, string? protocol, string status)
    {
        var device = WindowsPrintQueueProvider.MapQueue("Office Printer", port, "Office Driver", attributes, spoolerStatus);
        var renamed = WindowsPrintQueueProvider.MapQueue("Another Queue", port, null, 0, 0);
        var changed = WindowsPrintQueueProvider.MapQueue("OFFICE PRINTER", "Other port", "New Driver", 0, 0);
        Assert.NotEqual(renamed.DeviceId, device.DeviceId);
        Assert.Equal(changed.DeviceId, device.DeviceId);
        Assert.Matches("^win-print-[0-9a-f]{64}$", device.DeviceId);
        Assert.Equal(connection, device.ConnectionType);
        Assert.Equal(protocol, device.Protocol);
        Assert.Equal(status, device.Status);
        Assert.Equal("Office Driver", device.DriverName);
        Assert.False(device.Mock);
        Assert.True(device.DiscoveryOnly);
        Assert.Null(device.Scanner);
        Assert.Null(device.Printer);
        Assert.Empty(device.Capabilities.PaperTrays);
        Assert.Empty(device.Capabilities.Dpi);
    }

    [Fact]
    public void DiscoveryOnlyQueues_ArePrintVisibleAndRejectJobsBeforeStorage()
    {
        var queue = WindowsPrintQueueProvider.MapQueue("Office Printer", null, null, 0, 0);
        var provider = new StubProvider(() => [queue]);
        var scan = new Access(new Grant("scan", true, false), DateTime.MaxValue, CancellationToken.None);
        var print = new Access(new Grant("print", false, true), DateTime.MaxValue, CancellationToken.None);
        Assert.False(scan.CanSee(queue));
        Assert.True(print.CanSee(queue));
        Assert.True(Access.Console.CanSee(queue));

        var dataDirectory = Directory.CreateTempSubdirectory("otp-discovery-").FullName;
        try
        {
            var service = new JobService(dataDirectory, provider);
            var request = JsonSerializer.SerializeToElement(new { deviceId = queue.DeviceId });
            var pdf = "%PDF-1.4\n"u8.ToArray();
            var printError = Assert.Throws<JobException>(() =>
                service.Submit("print", "queue-print", request, pdf, print.Subject, print.CanSee));
            Assert.Equal(409, printError.StatusCode);
            Assert.Equal(JobErrorCodes.DeviceDiscoveryOnly, printError.Code);
            var hidden = Assert.Throws<JobException>(() =>
                service.Submit("scan", "hidden-queue", request, null, scan.Subject, scan.CanSee));
            Assert.Equal(404, hidden.StatusCode);
            Assert.Equal("device.notFound", hidden.Code);
            var consoleScan = Assert.Throws<JobException>(() => service.Submit("scan", "queue-scan", request, null));
            Assert.Equal(JobErrorCodes.DeviceDiscoveryOnly, consoleScan.Code);
            Assert.Empty(service.List("print", print.Subject));
            Assert.Empty(service.List("scan"));
            Assert.Empty(Directory.EnumerateFileSystemEntries(Path.Combine(dataDirectory, "jobs")));
        }
        finally
        {
            TestDataDirectory.Delete(dataDirectory);
        }
    }

    [Fact]
    public void WindowsProvider_QuietlyReturnsEmptyOnOtherPlatforms()
    {
        if (!OperatingSystem.IsWindows())
        {
            var provider = new WindowsPrintQueueProvider();
            Assert.Empty(provider.Discover());
            Assert.Null(provider.Find("win-print-missing"));
        }
    }

    private sealed class StubProvider(Func<IReadOnlyList<DeviceAdapter>> discover) : IDeviceProvider
    {
        public IReadOnlyList<DeviceAdapter> Discover() => discover();
        public DeviceAdapter? Find(string deviceId) => Discover().FirstOrDefault(device => device.DeviceId == deviceId);
    }
}
