using OpenTwainPrint.Client;
using OpenTwainPrint.Desktop.Services;
using OpenTwainPrint.Desktop.ViewModels;
using OpenTwainPrint.Desktop.Services.Documents;
using SkiaSharp;
using Xunit;

namespace OpenTwainPrint.Desktop.Tests;

public sealed class OfficeViewModelTests
{
    [Fact]
    public async Task TabAndDeviceSwitch_RestoresPaperAndScaling()
    {
        await using var vm = new OfficeViewModel(new TestAgent(), new TestDialogs());
        await vm.RefreshDevicesCommand.ExecuteAsync(null);
        Assert.Null(vm.SelectedDevice);
        Assert.Null(vm.ScanBlockReason);
        vm.SelectedDevice = vm.Devices.Single(d => d.DeviceId == "combined");
        Assert.Equal("A4", vm.SelectedScanSize?.Value);
        vm.SelectedScanSize = vm.ScanSizeChoices.Single(s => s.Value == "A5");

        vm.ShowPrintCommand.Execute(null);
        Assert.Null(vm.SelectedDevice);
        Assert.Equal(UiText.PickPdfStep, vm.NextStep);
        Assert.Null(vm.PrintBlockReason);
        vm.SelectedDevice = vm.Devices.Single(d => d.DeviceId == "combined");
        Assert.False(vm.CanStartPrint);
        Assert.False(vm.StartPrintCommand.CanExecute(null));
        var a5 = DeviceChoices.MediaKey(148, 210);
        vm.SelectedPrintSize = vm.PrintSizeChoices.Single(s => s.Value == a5);
        vm.SelectedScaling = vm.ScalingChoices.Single(s => s.Value == "fit");

        vm.SelectedDevice = vm.Devices.Single(d => d.DeviceId == "letter");
        Assert.Equal("Letter", Assert.Single(vm.PrintSizeChoices).Label);
        Assert.Equal("fit", vm.SelectedScaling?.Value);
        vm.SelectedDevice = vm.Devices.Single(d => d.DeviceId == "combined");
        Assert.Equal(a5, vm.SelectedPrintSize?.Value);
        Assert.Equal("fit", vm.SelectedScaling?.Value);

        vm.ShowScanCommand.Execute(null);
        Assert.Equal("combined", vm.SelectedDevice?.DeviceId);
        Assert.Equal("A5", vm.SelectedScanSize?.Value);
        Assert.False(vm.CanStartPrint);
        vm.ShowPrintCommand.Execute(null);
        Assert.Equal("combined", vm.SelectedDevice?.DeviceId);
        Assert.Equal(a5, vm.SelectedPrintSize?.Value);
        Assert.Equal("fit", vm.SelectedScaling?.Value);
    }

    [Fact]
    public async Task CopiesAndDeviceParameters_FollowCapabilitiesAndClearOnSwitchOrFailure()
    {
        await using var vm = new OfficeViewModel(new TestAgent(), new TestDialogs());
        await vm.RefreshDevicesCommand.ExecuteAsync(null);
        vm.ShowPrintCommand.Execute(null);
        Assert.False(vm.CapabilitiesReady);
        Assert.False(vm.CanChangeCopies);
        Assert.Null(vm.CopiesHint);
        Assert.Null(vm.SelectedPrintSize);
        Assert.Empty(vm.PrintSizeChoices);

        vm.SelectedDevice = vm.Devices.Single(d => d.DeviceId == "combined");
        Assert.True(vm.CapabilitiesReady);
        Assert.True(vm.CanChangeCopies);
        Assert.True(vm.CanIncreaseCopies);
        Assert.False(vm.CanDecreaseCopies);
        Assert.Equal(1, vm.CopiesMin);
        Assert.Equal(5, vm.CopiesMax);
        Assert.Null(vm.CopiesHint);
        vm.IncreaseCopiesCommand.Execute(null);
        Assert.Equal(2, vm.Copies);
        Assert.True(vm.CanDecreaseCopies);
        vm.Copies = 0;
        Assert.Equal(1, vm.Copies);
        vm.Copies = 99;
        Assert.Equal(5, vm.Copies);
        Assert.False(vm.CanIncreaseCopies);
        vm.DecreaseCopiesCommand.Execute(null);
        Assert.Equal(4, vm.Copies);
        vm.Copies = 3;

        vm.SelectedDevice = vm.Devices.Single(d => d.DeviceId == "letter");
        Assert.True(vm.CapabilitiesReady);
        Assert.False(vm.CanChangeCopies);
        Assert.Equal(1, vm.Copies);
        Assert.Equal(1, vm.CopiesMax);
        Assert.Equal("当前打印机仅支持 1 份（驱动上限），无法增减", vm.CopiesHint);
        vm.Copies = 3;
        Assert.Equal(1, vm.Copies);

        vm.SelectedDevice = vm.Devices.Single(d => d.DeviceId == "broken");
        Assert.False(vm.CapabilitiesReady);
        Assert.False(vm.CanChangeCopies);
        Assert.Equal(1, vm.Copies);
        Assert.Null(vm.CopiesHint);
        Assert.Null(vm.SelectedPrintSize);
        Assert.Empty(vm.PrintSizeChoices);
        Assert.False(vm.CanToggleDuplex);
        Assert.False(vm.CanToggleColor);

        vm.SelectedDevice = null;
        Assert.False(vm.CapabilitiesReady);
        Assert.Empty(vm.PrintSizeChoices);

        vm.ShowScanCommand.Execute(null);
        Assert.False(vm.CapabilitiesReady);
        Assert.Empty(vm.ScanSizeChoices);
        vm.SelectedDevice = vm.Devices.Single(d => d.DeviceId == "combined");
        Assert.True(vm.CapabilitiesReady);
        Assert.NotEmpty(vm.ScanSizeChoices);
        vm.SelectedDevice = vm.Devices.Single(d => d.DeviceId == "broken");
        Assert.False(vm.CapabilitiesReady);
        Assert.Null(vm.SelectedScanSize);
        Assert.Empty(vm.ScanSizeChoices);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task PrintPreview_ValidatesRangesAndSubmitsTheSelectedLayout(bool deviceFirst)
    {
        Avalonia.Skia.SkiaPlatform.Initialize();
        var agent = new TestAgent();
        var dialogs = new TestDialogs();
        await using var vm = new OfficeViewModel(agent, dialogs);
        var image = Path.GetTempFileName();
        var pdfPath = Path.GetTempFileName();
        try
        {
            using var bitmap = new SKBitmap(48, 64);
            bitmap.Erase(SKColors.Teal);
            using var png = bitmap.Encode(SKEncodedImageFormat.Png, 100);
            var bytes = png.ToArray();
            await File.WriteAllBytesAsync(image, bytes);
            await using var docs = DocumentSessionFactory.Create();
            await File.WriteAllBytesAsync(pdfPath, await docs.MergeImagesToPdfAsync([bytes, bytes], PaperMm.A4));
            dialogs.Paths = [pdfPath, image];
            vm.ShowPrintCommand.Execute(null);
            await vm.RefreshDevicesCommand.ExecuteAsync(null);
            if (deviceFirst)
                vm.SelectedDevice = vm.Devices.Single(d => d.DeviceId == "combined");
            await vm.PickPdfCommand.ExecuteAsync(null);
            Assert.True(vm.PrintViewer.HasPage, vm.Error ?? vm.PrintPreviewError);
            Assert.Equal(3, vm.SourcePageCount);
            if (!deviceFirst)
            {
                Assert.Null(vm.SelectedDevice);
                Assert.False(vm.CanStartPrint);
                vm.SelectedDevice = vm.Devices.Single(d => d.DeviceId == "combined");
            }
            await WaitForPreviewAsync(vm);
            await vm.PrintViewer.NextCommand.ExecuteAsync(null);
            Assert.Equal(2, vm.CurrentSourcePage);
            vm.SelectedPageRange = vm.PageRangeChoices.Single(c => c.Value == "current");
            await WaitForPreviewAsync(vm);
            Assert.Equal(2, vm.CurrentSourcePage);
            Assert.Equal(0, vm.PrintViewer.PageIndex);
            vm.SelectedPageRange = vm.PageRangeChoices.Single(c => c.Value == "custom");
            await WaitForPreviewAsync(vm);
            Assert.NotNull(vm.PrintPreviewError);
            Assert.False(vm.StartPrintCommand.CanExecute(null));
            vm.CustomPageRange = "4-5";
            await WaitForPreviewAsync(vm);
            Assert.NotNull(vm.PrintPreviewError);
            Assert.False(vm.StartPrintCommand.CanExecute(null));

            vm.CustomPageRange = "1,3";
            vm.SelectedNUp = vm.NUpChoices.Single(c => c.Value == "2");
            vm.SelectedOrientation = vm.OrientationChoices.Single(c => c.Value == "landscape");
            vm.Copies = 2;
            vm.Duplex = true;
            Assert.True(vm.ShowEdge);
            vm.SelectedEdge = vm.EdgeChoices.Single(c => c.Value == "shortEdge");
            vm.OffsetX = -1.2m;
            vm.OffsetY = 0.8m;
            await WaitForPreviewAsync(vm);
            Assert.True(vm.CanStartPrint, vm.Error ?? vm.PrintPreviewError);
            Assert.Contains("选中 2/3 页 · 共 2 张", vm.PrintSummary);
            await vm.StartPrintCommand.ExecuteAsync(null);
            Assert.Equal("确认真机打印", dialogs.ConfirmationTitle);
            Assert.Contains("横向", dialogs.ConfirmationMessage);
            Assert.Equal("none", agent.Printed?.Scaling);
            Assert.Equal(2, agent.Printed?.Copies);
            Assert.True(agent.Printed?.Duplex);
            Assert.Equal("shortEdge", agent.Printed?.DuplexEdge);
            Assert.Equal(-1.2, agent.Printed?.OffsetMm?.X);
            Assert.Equal(0.8, agent.Printed?.OffsetMm?.Y);
            Assert.NotNull(agent.PrintedPdf);
            Assert.Contains("打印已提交", vm.Progress);
            await File.WriteAllBytesAsync(pdfPath, agent.PrintedPdf);
            await docs.LoadAsync([pdfPath]);
            Assert.Equal(1, docs.PageCount);

            await File.WriteAllTextAsync(image, "invalid");
            dialogs.Paths = [image];
            await vm.PickPdfCommand.ExecuteAsync(null);
            Assert.False(vm.HasPdf);
            Assert.False(vm.CanStartPrint);
            Assert.Equal("未选择文件", vm.PdfName);
        }
        finally
        {
            File.Delete(image);
            File.Delete(pdfPath);
        }
    }

    [Fact]
    public async Task ScanExports_PreserveRotationAndRequireAllPagesForPdf()
    {
        Avalonia.Skia.SkiaPlatform.Initialize();
        using var bitmap = new SKBitmap(60, 30);
        bitmap.Erase(SKColors.Teal);
        using var jpeg = bitmap.Encode(SKEncodedImageFormat.Jpeg, 90);
        var job = new JobDto { JobId = "scan", DeviceId = "combined", Kind = JobKinds.Scan, Status = JobStatuses.Completed, PageCount = 1 };
        var agent = new TestAgent { ScanJob = job, ScanBytes = jpeg.ToArray(), ExpectedPages = 2 };
        var directory = Directory.CreateTempSubdirectory();
        var dialogs = new TestDialogs { SaveDirectory = directory.FullName };
        await using var vm = new OfficeViewModel(agent, dialogs);
        try
        {
            await vm.OpenJobCommand.ExecuteAsync(new JobRow(job));
            vm.ScanViewer.RotateCommand.Execute(null);
            await vm.SaveJpegCommand.ExecuteAsync(null);
            await vm.SavePngCommand.ExecuteAsync(null);
            using var savedJpeg = SKBitmap.Decode(Path.Combine(directory.FullName, "scan-001.jpg"));
            using var savedPng = SKBitmap.Decode(Path.Combine(directory.FullName, "scan-001.png"));
            Assert.Equal((30, 60), (savedJpeg.Width, savedJpeg.Height));
            Assert.Equal((30, 60), (savedPng.Width, savedPng.Height));

            var pdfPath = Path.Combine(directory.FullName, "scan.pdf");
            await vm.SaveScanPdfCommand.ExecuteAsync(null);
            Assert.False(File.Exists(pdfPath));
            agent.ExpectedPages = 1;
            await vm.SaveScanPdfCommand.ExecuteAsync(null);
            await using var session = DocumentSessionFactory.Create();
            await session.LoadAsync([pdfPath]);
            Assert.Equal(1, session.PageCount);
            using var rendered = SKBitmap.Decode(await session.RenderPageAsync(0, new RasterOptions { MaxEdgePx = 300 }));
            var ink = from y in Enumerable.Range(0, rendered.Height)
                      from x in Enumerable.Range(0, rendered.Width)
                      where rendered.GetPixel(x, y).Red < 70
                      select (x, y);
            var pixels = ink.ToArray();
            Assert.NotEmpty(pixels);
            Assert.True(pixels.Max(p => p.y) - pixels.Min(p => p.y) > pixels.Max(p => p.x) - pixels.Min(p => p.x));
        }
        finally { directory.Delete(recursive: true); }
    }

    private static async Task WaitForPreviewAsync(OfficeViewModel vm)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        while (vm.PrintPreviewPending)
            await Task.Delay(15, timeout.Token);
    }

    private sealed class TestDialogs : IDesktopDialogs
    {
        public IReadOnlyList<string> Paths { get; set; } = [];
        public string? SaveDirectory { get; init; }
        public string? ConfirmationTitle { get; private set; }
        public string? ConfirmationMessage { get; private set; }
        public bool PresetManagerOpened { get; private set; }
        public Task ShowPresetManagerAsync(object viewModel)
        {
            PresetManagerOpened = true;
            return Task.CompletedTask;
        }
        public Task<bool> ConfirmAsync(string title, string message)
        {
            ConfirmationTitle = title;
            ConfirmationMessage = message;
            return Task.FromResult(true);
        }
        public string? ConfirmationOwner { get; private set; }
        public object? PickerOwner { get; private set; }
        public Task<IReadOnlyList<string>> PickPrintFilesAsync() => Task.FromResult(Paths);
        public Task AlertAsync(string title, string message) => throw new NotSupportedException();
        public Task<string?> PickSaveJpegAsync(string suggestedName) => SavePath(suggestedName);
        public Task<string?> PickSavePngAsync(string suggestedName) => SavePath(suggestedName);
        public Task<string?> PickSavePdfAsync(string suggestedName) => SavePath(suggestedName);
        private Task<string?> SavePath(string name) => Task.FromResult(SaveDirectory is null ? null : Path.Combine(SaveDirectory, name));
    }

    [Fact]
    public async Task PresetsApplyOnlySupportedChoicesAndResetCalibrationWhenPathChanges()
    {
        var agent = new TestAgent();
        var dialogs = new TestDialogs();
        await using var vm = new OfficeViewModel(agent, dialogs);
        await vm.RefreshDevicesCommand.ExecuteAsync(null);
        vm.SelectedDevice = vm.Devices.Single(d => d.DeviceId == "combined");
        vm.SelectedScanSize = vm.ScanSizeChoices.Single(s => s.Value == "A5");
        vm.SelectedPreset = vm.PresetChoices.Single(p => p.Value == "exam");
        vm.ApplyPresetCommand.Execute(null);
        Assert.Contains("不支持", vm.PresetMessage);
        Assert.Equal("A5", vm.SelectedScanSize.Value);
        vm.SelectedPreset = vm.PresetChoices.Single(p => p.Value == "homework");
        vm.ApplyPresetCommand.Execute(null);
        Assert.Equal("A4", vm.SelectedScanSize.Value);
        Assert.Equal(90, vm.JpegQuality);
        vm.ShowPrintCommand.Execute(null);
        vm.SelectedDevice = vm.Devices.Single(d => d.DeviceId == "combined");
        vm.ApplyPresetCommand.Execute(null);
        Assert.Equal("none", vm.SelectedScaling?.Value);
        Assert.True(vm.Color);
        Assert.False(vm.Duplex);
        await vm.CalibrationCommand.ExecuteAsync("read");
        Assert.Equal(-1.2m, vm.OffsetX);
        Assert.True(vm.HasActiveOffset);
        Assert.Contains("已生效偏移", vm.CalibrationHint);
        Assert.Contains("全部页", vm.MorePrintSummary);
        Assert.False(vm.MorePrintExpanded);
        Assert.False(vm.CalibrationExpanded);
        vm.Duplex = true;
        Assert.Equal(0m, vm.OffsetX);
        Assert.False(vm.HasActiveOffset);
        Assert.Equal("未设偏移", vm.CalibrationHint);
        Assert.Null(agent.Printed);
        await vm.OpenPresetManagerCommand.ExecuteAsync(null);
        Assert.True(dialogs.PresetManagerOpened);
        await vm.ManagePresetsCommand.ExecuteAsync("update");
        Assert.Equal("覆盖预设", dialogs.ConfirmationTitle);
        await vm.ManagePresetsCommand.ExecuteAsync("delete");
        Assert.Equal("删除预设", dialogs.ConfirmationTitle);
    }

    private sealed class TestAgent : IAgentClient, ICalibrationClient, IPresetClient
    {
        public Task<PresetSnapshotDto> PresetsAsync(string kind, string action, string? revision, object? config, CancellationToken token) =>
            Task.FromResult(new PresetSnapshotDto("1", new(1, kind, kind == "scan" ?
                [new("homework", "作业", "feeder", "A4", Dpi:300, ColorMode:"grayscale", JpegQuality:90),
                 new("exam", "试卷", "duplex", "A3", Dpi:300, ColorMode:"grayscale", JpegQuality:90)] :
                [new("red", "套印", Copies:1, Duplex:false, Color:true, Scaling:"none")])));
        public Task<CalibrationDto> CalibrationAsync(string action, PrintOptions options, CancellationToken token) =>
            Task.FromResult(new CalibrationDto(true, -1.2, 0.8));
        public Task<IReadOnlyList<DeviceDto>> DiscoverAsync(CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<DeviceDto>>([
                new() { DeviceId = "combined", Name = "Combined", Status = "online", CanScan = true, CanPrint = true },
                new() { DeviceId = "letter", Name = "Letter", Status = "online", CanScan = false, CanPrint = true },
                new() { DeviceId = "broken", Name = "Broken", Status = "online", CanScan = true, CanPrint = true },
            ]);

        public Task<CapabilitiesDto> GetCapabilitiesAsync(string deviceId, CancellationToken cancellationToken)
        {
            if (deviceId == "broken")
                return Task.FromException<CapabilitiesDto>(new InvalidOperationException("能力加载失败"));
            var letter = deviceId == "letter";
            var sizes = letter
                ? new PaperSizeInfo[] { new() { Name = "Letter", WidthMm = 215.9, HeightMm = 279.4 } }
                : [new() { Name = "A4", WidthMm = 210, HeightMm = 297 }, new() { Name = "A5", WidthMm = 148, HeightMm = 210 }];
            return Task.FromResult(new CapabilitiesDto
            {
                Formats = ["jpeg"], Dpi = [300], ColorModes = ["grayscale"], PaperSources = ["feeder"],
                ScanPaperSizes = new() { Sizes = sizes },
                PrintPaperSizes = new() { Sizes = sizes }, PaperTrays = ["default"],
                PrintOptions = new()
                {
                    MediaSizes = sizes.Select(s => new PrintMediaSize { WidthMm = s.WidthMm, HeightMm = s.HeightMm }).ToArray(),
                    ScalingModes = letter ? ["none"] : ["none", "fit"],
                    DuplexEdges = letter ? [] : ["longEdge", "shortEdge"],
                    Copies = new() { Min = 1, Max = letter ? 1 : 5 }, Duplex = letter ? [false] : [false, true], Color = letter ? [false] : [true, false],
                },
            });
        }

        public Task<IReadOnlyList<JobDto>> ListJobsAsync(JobKind kind, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<JobDto>>([]);
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        public Task<HealthDto> HealthAsync(CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<VersionDto> VersionAsync(CancellationToken cancellationToken) =>
            Task.FromResult(new VersionDto { Version = "0.0.0", Platform = "win-x64", Flavor = "full" });
        public Task<AppUpdateCheckDto> GetUpdateAsync(CancellationToken cancellationToken) =>
            Task.FromResult(new AppUpdateCheckDto { CurrentVersion = "0.0.0", Status = "idle" });
        public Task<AppUpdateCheckDto> CheckUpdateAsync(CancellationToken cancellationToken) => GetUpdateAsync(cancellationToken);
        public Task<AppUpdateApplyDto> ApplyUpdateAsync(CancellationToken cancellationToken) =>
            Task.FromResult(new AppUpdateApplyDto { Started = false, Status = "current" });
        public Task<IReadOnlyList<DeviceDto>> GetDevicesAsync(CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<DeviceDto> GetDeviceStatusAsync(string deviceId, CancellationToken cancellationToken) =>
            Task.FromResult(new DeviceDto { DeviceId = deviceId, Name = deviceId, Status = "online" });
        public JobDto? ScanJob { get; init; }
        public byte[]? ScanBytes { get; init; }
        public int ExpectedPages { get; set; }
        public Task<JobDto> GetJobAsync(JobKind kind, string jobId, CancellationToken cancellationToken) =>
            Task.FromResult(new JobDto { JobId = jobId, DeviceId = ScanJob!.DeviceId, Kind = JobKinds.Scan, Status = ScanJob.Status, PageCount = ExpectedPages });
        public Task<IReadOnlyList<ScanPageDto>> GetPagesAsync(string jobId, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<ScanPageDto>>([new() { PageId = "page", Sequence = 1 }]);
        public Task<byte[]> GetPageAsync(string jobId, string pageId, CancellationToken cancellationToken) => Task.FromResult(ScanBytes!);
        public Task<JobDto> ScanAsync(ScanOptions options, string? idempotencyKey, CancellationToken cancellationToken) => throw new NotSupportedException();
        public PrintOptions? Printed { get; private set; }
        public byte[]? PrintedPdf { get; private set; }

        public async Task<JobDto> PrintAsync(Stream pdf, PrintOptions options, string? idempotencyKey, string fileName, CancellationToken cancellationToken)
        {
            using var output = new MemoryStream();
            await pdf.CopyToAsync(output, cancellationToken);
            Printed = options;
            PrintedPdf = output.ToArray();
            return new JobDto { JobId = "printed", DeviceId = options.DeviceId!, Kind = JobKinds.Print, Status = JobStatuses.Accepted };
        }
        public Task<JobDto> PrintAsync(ReadOnlyMemory<byte> pdf, PrintOptions options, string? idempotencyKey, string fileName, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<JobDto> CancelAsync(JobKind kind, string jobId, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task DeleteJobAsync(JobKind kind, string jobId, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<JobDto> ResumePrintAsync(string jobId, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<PrintTrackingDto> GetPrintTrackingAsync(string jobId, CancellationToken cancellationToken) =>
            Task.FromResult(new PrintTrackingDto
            {
                JobId = jobId,
                Source = PrintTrackingSources.Mock,
                ExternalJobId = null,
                State = PrintTrackingStates.Unavailable,
                Reasons = [],
                ImpressionsCompleted = null,
                ImpressionsTotal = null,
                SheetsCompleted = null,
                SheetsTotal = null,
                ObservedAt = DateTimeOffset.UtcNow,
                Live = false,
            });
        public IDisposable Watch(Action<JobEvent> onEvent, Action<WatchState> onState) => throw new NotSupportedException();
    }
}
