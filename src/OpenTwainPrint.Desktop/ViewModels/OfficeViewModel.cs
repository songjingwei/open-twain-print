using System.Collections.ObjectModel;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using OpenTwainPrint.Client;
using OpenTwainPrint.Desktop.Services;

namespace OpenTwainPrint.Desktop.ViewModels;

public sealed partial class OfficeViewModel : ObservableObject, IAsyncDisposable
{
    private readonly IAgentClient _client;
    private readonly IDesktopDialogs _dialogs;
    private IDisposable? _watch;
    private CancellationTokenSource _cts = new();
    private byte[]? _currentJpeg;
    private string? _pdfPath;
    private byte[]? _pdfBytes;

    public OfficeViewModel(IAgentClient client, IDesktopDialogs dialogs)
    {
        _client = client;
        _dialogs = dialogs;
    }

    public ObservableCollection<DeviceRow> Devices { get; } = [];
    public ObservableCollection<JobRow> Jobs { get; } = [];
    public ObservableCollection<ChoiceOption> DpiChoices { get; } = [];
    public ObservableCollection<ChoiceOption> ColorChoices { get; } = [];
    public ObservableCollection<ChoiceOption> SourceChoices { get; } = [];
    public ObservableCollection<ChoiceOption> TrayChoices { get; } = [];

    [ObservableProperty] private string _tab = "scan";
    [ObservableProperty] private DeviceRow? _selectedDevice;
    [ObservableProperty] private string _deviceHint = "请刷新以发现可用设备";
    [ObservableProperty] private bool _deviceHintWarn;
    [ObservableProperty] private string _connectionLabel = "未连接";
    [ObservableProperty] private bool _serviceOk;
    [ObservableProperty] private string _serviceMode = "";
    [ObservableProperty] private WatchState _watchState = WatchState.Disconnected;
    [ObservableProperty] private string? _error;
    [ObservableProperty] private string _progress = "";
    [ObservableProperty] private bool _busy;
    [ObservableProperty] private int? _dpi;
    [ObservableProperty] private ChoiceOption? _selectedDpi;
    [ObservableProperty] private string? _colorMode;
    [ObservableProperty] private ChoiceOption? _selectedColor;
    [ObservableProperty] private string? _paperSource;
    [ObservableProperty] private ChoiceOption? _selectedSource;
    [ObservableProperty] private int _jpegQuality = 85;
    [ObservableProperty] private string? _paperTray;
    [ObservableProperty] private ChoiceOption? _selectedTray;
    [ObservableProperty] private int _copies = 1;
    [ObservableProperty] private bool _duplex;
    [ObservableProperty] private bool _color = true;
    [ObservableProperty] private string _pdfName = "未选择 PDF";
    [ObservableProperty] private Bitmap? _preview;
    [ObservableProperty] private string _previewCaption = "扫描完成后可翻页预览";
    [ObservableProperty] private int _pageIndex;
    [ObservableProperty] private int _pageCount;
    [ObservableProperty] private JobRow? _selectedJob;
    [ObservableProperty] private string _agentUrlText = "";
    [ObservableProperty] private bool _canPrevPage;
    [ObservableProperty] private bool _canNextPage;
    [ObservableProperty] private bool _canSaveJpeg;
    [ObservableProperty] private string? _scanBlockReason;
    [ObservableProperty] private string? _printBlockReason;
    [ObservableProperty] private CapabilitiesDto? _capabilities;
    [ObservableProperty] private int _copiesMin = 1;
    [ObservableProperty] private int _copiesMax = 1;
    [ObservableProperty] private bool _canToggleDuplex;
    [ObservableProperty] private bool _canToggleColor;
    [ObservableProperty] private bool _capabilitiesReady;

    private IReadOnlyList<ScanPageDto> _pages = [];
    private string? _previewJobId;
    private readonly PreviewSession _previewSession = new();
    private int _capabilitiesGeneration;
    private string? _capabilitiesDeviceId;
    private int _jobsGeneration;
    private bool _applyingChoices;

    public bool IsScanTab => Tab == "scan";
    public bool IsPrintTab => Tab == "print";
    public bool IsJobsTab => Tab == "jobs";
    public bool CanStartScan => !Busy && CapabilitiesReady && ScanBlockReason is null && UiText.CanSubmitScan(SelectedDevice?.Device);
    public bool CanStartPrint => !Busy && CapabilitiesReady && PrintBlockReason is null && UiText.CanSubmitPrint(SelectedDevice?.Device);

    partial void OnTabChanged(string value)
    {
        OnPropertyChanged(nameof(IsScanTab));
        OnPropertyChanged(nameof(IsPrintTab));
        OnPropertyChanged(nameof(IsJobsTab));
        RefreshHint();
        NotifySubmitState();
    }

    partial void OnSelectedDeviceChanged(DeviceRow? value)
    {
        RefreshHint();
        _ = LoadCapabilitiesAsync();
    }

    partial void OnPaperSourceChanged(string? value)
    {
        if (_applyingChoices)
            return;
        ApplyScanChoices();
    }

    partial void OnSelectedDpiChanged(ChoiceOption? value)
    {
        if (value is null || _applyingChoices)
            return;
        if (int.TryParse(value.Value, out var dpi))
            Dpi = dpi;
    }

    partial void OnSelectedColorChanged(ChoiceOption? value)
    {
        if (value is null || _applyingChoices)
            return;
        ColorMode = value.Value;
    }

    partial void OnSelectedSourceChanged(ChoiceOption? value)
    {
        if (value is null || _applyingChoices)
            return;
        PaperSource = value.Value;
    }

    partial void OnSelectedTrayChanged(ChoiceOption? value)
    {
        if (value is null || _applyingChoices)
            return;
        PaperTray = value.Value;
    }

    public async Task StartAsync()
    {
        BeginWatch();
        await RefreshAllAsync().ConfigureAwait(true);
    }

    public void BeginWatch()
    {
        _watch?.Dispose();
        _watch = _client.Watch(
            evt => Dispatcher.UIThread.Post(() => _ = OnEventAsync(evt)),
            state => Dispatcher.UIThread.Post(() => OnWatchState(state)));
    }

    [RelayCommand]
    private void ShowScan() => Tab = "scan";

    [RelayCommand]
    private void ShowPrint() => Tab = "print";

    [RelayCommand]
    private void ShowJobs() => Tab = "jobs";

    [RelayCommand]
    private void DismissError() => Error = null;

    [RelayCommand]
    private async Task ReconnectAsync()
    {
        Error = null;
        BeginWatch();
        await RefreshAllAsync().ConfigureAwait(true);
    }

    [RelayCommand]
    private async Task RefreshDevicesAsync()
    {
        await RunAsync("正在发现设备…", async ct =>
        {
            var list = await _client.DiscoverAsync(ct).ConfigureAwait(true);
            ApplyDevices(list);
        }).ConfigureAwait(true);
    }

    [RelayCommand]
    private async Task RefreshAllAsync()
    {
        await RunAsync("正在刷新…", async ct =>
        {
            try
            {
                var health = await _client.HealthAsync(ct).ConfigureAwait(true);
                ServiceOk = string.Equals(health.Status, "ok", StringComparison.OrdinalIgnoreCase);
                ServiceMode = health.Mode ?? "";
            }
            catch (Exception ex)
            {
                ServiceOk = false;
                throw new InvalidOperationException(FormatError(ex) + " 可稍后点「重连」或「刷新」。", ex);
            }

            IReadOnlyList<DeviceDto> devices;
            try
            {
                devices = await _client.DiscoverAsync(ct).ConfigureAwait(true);
            }
            catch
            {
                devices = await _client.GetDevicesAsync(ct).ConfigureAwait(true);
            }

            ApplyDevices(devices);
            await ReloadJobsAsync(ct).ConfigureAwait(true);
        }).ConfigureAwait(true);
    }

    [RelayCommand]
    private async Task StartScanAsync()
    {
        var device = SelectedDevice?.Device;
        if (!UiText.CanSubmitScan(device))
        {
            Error = device?.DiscoveryOnly == true ? "该队列仅供查看，不能提交扫描。" : "请先手选一台可扫描设备。";
            return;
        }

        if (!CapabilitiesReady || Capabilities is null || _capabilitiesDeviceId != device!.DeviceId)
        {
            Error = "设备能力尚未加载完成，请稍候再扫描。";
            return;
        }

        var reason = DeviceChoices.ScanBlockedReason(Capabilities, device.Mock, PaperSource);
        if (reason is not null)
        {
            Error = reason;
            return;
        }

        if (!device.Mock)
        {
            var ok = await _dialogs.ConfirmAsync(
                "开始扫描",
                $"将使用「{device.Name}」扫描。请确认纸张已就位。是否继续？").ConfigureAwait(true);
            if (!ok)
                return;
        }

        await RunAsync(device.Mock ? "正在提交模拟扫描…" : "正在提交扫描…", async ct =>
        {
            var job = await _client.ScanAsync(new ScanOptions
            {
                DeviceId = device.DeviceId,
                Dpi = Dpi,
                ColorMode = ColorMode,
                PaperSource = PaperSource,
                PageSize = "A4",
                Format = "jpeg",
                JpegQuality = JpegQuality,
            }, cancellationToken: ct).ConfigureAwait(true);
            await ShowScanJobAsync(job, ct).ConfigureAwait(true);
            await ReloadJobsAsync(ct).ConfigureAwait(true);
        }).ConfigureAwait(true);
    }

    [RelayCommand]
    private async Task PickPdfAsync()
    {
        var path = await _dialogs.PickPdfAsync().ConfigureAwait(true);
        if (string.IsNullOrEmpty(path))
            return;
        try
        {
            var bytes = await File.ReadAllBytesAsync(path).ConfigureAwait(true);
            if (bytes.Length > 10 * 1024 * 1024)
            {
                Error = "PDF 不能超过 10 MB。";
                return;
            }

            _pdfPath = path;
            _pdfBytes = bytes;
            PdfName = Path.GetFileName(path) + $"（{bytes.Length / 1024.0:0} KB）";
            Error = null;
        }
        catch (Exception ex)
        {
            Error = FormatError(ex);
        }
    }

    [RelayCommand]
    private async Task StartPrintAsync()
    {
        var device = SelectedDevice?.Device;
        if (!UiText.CanSubmitPrint(device))
        {
            Error = device?.DiscoveryOnly == true ? "该队列仅供查看，不能提交打印。" : "请先手选一台可打印设备。";
            return;
        }

        if (!CapabilitiesReady || Capabilities is null || _capabilitiesDeviceId != device!.DeviceId)
        {
            Error = "设备能力尚未加载完成，请稍候再打印。";
            return;
        }

        if (PrintBlockReason is not null)
        {
            Error = PrintBlockReason;
            return;
        }

        if (_pdfBytes is null || _pdfPath is null)
        {
            Error = "请先选择要打印的 PDF。";
            return;
        }

        ApplyPrintChoices();
        if (!device.Mock)
        {
            var ok = await _dialogs.ConfirmAsync(
                "确认真机打印",
                $"将把 PDF「{Path.GetFileName(_pdfPath)}」发送到「{device.Name}」，会实际出纸。\n份数 {Copies}，{(Duplex ? "双面" : "单面")}，{(Color ? "彩色" : "黑白")}。\n完成仅表示系统已接收，请核对纸张。是否继续？").ConfigureAwait(true);
            if (!ok)
                return;
        }
        else
        {
            var ok = await _dialogs.ConfirmAsync(
                "模拟打印",
                "当前是模拟打印机，不会出纸。是否提交？").ConfigureAwait(true);
            if (!ok)
                return;
        }

        await RunAsync(device.Mock ? "正在提交模拟打印…" : "正在提交打印…", async ct =>
        {
            await using var stream = new MemoryStream(_pdfBytes, writable: false);
            var job = await _client.PrintAsync(stream, new PrintOptions
            {
                DeviceId = device.DeviceId,
                PaperTray = PaperTray,
                MediaSize = new PrintMediaSize { WidthMm = 210, HeightMm = 297 },
                Scaling = "none",
                OffsetMm = new PrintOffsetMm { X = 0, Y = 0 },
                Copies = Copies,
                Duplex = Duplex,
                Color = Color,
            }, fileName: Path.GetFileName(_pdfPath), cancellationToken: ct).ConfigureAwait(true);
            await ReloadJobsAsync(ct).ConfigureAwait(true);
            SelectedJob = Jobs.FirstOrDefault(j => j.JobId == job.JobId);
            Tab = "jobs";
            Progress = device.Mock
                ? $"模拟打印已受理（{job.JobId}），不会出纸。"
                : $"打印已提交（{job.JobId}）。完成表示系统已接收，请核对实际出纸。";
        }).ConfigureAwait(true);
    }

    [RelayCommand]
    private async Task CancelJobAsync(JobRow? row)
    {
        row ??= SelectedJob;
        if (row is null || !row.CanCancel)
            return;
        var kind = row.Job.Kind == JobKinds.Print ? JobKind.Print : JobKind.Scan;
        await RunAsync("正在取消…", async ct =>
        {
            await _client.CancelAsync(kind, row.JobId, ct).ConfigureAwait(true);
            await ReloadJobsAsync(ct).ConfigureAwait(true);
        }).ConfigureAwait(true);
    }

    [RelayCommand]
    private async Task ResumeJobAsync(JobRow? row)
    {
        row ??= SelectedJob;
        if (row is null || !row.CanResume)
            return;
        await RunAsync("正在恢复打印…", async ct =>
        {
            await _client.ResumePrintAsync(row.JobId, ct).ConfigureAwait(true);
            await ReloadJobsAsync(ct).ConfigureAwait(true);
        }).ConfigureAwait(true);
    }

    [RelayCommand]
    private async Task OpenJobAsync(JobRow? row)
    {
        if (row is null)
            return;
        SelectedJob = row;
        if (row.Job.Kind != JobKinds.Print)
        {
            Tab = "scan";
            _previewSession.Begin(row.JobId);
            await ShowScanJobAsync(row.Job, _cts.Token).ConfigureAwait(true);
        }
        else
        {
            Tab = "jobs";
        }
    }

    [RelayCommand]
    private async Task PrevPageAsync()
    {
        if (PageIndex <= 0)
            return;
        await LoadPageAsync(PageIndex - 1).ConfigureAwait(true);
    }

    [RelayCommand]
    private async Task NextPageAsync()
    {
        if (PageIndex + 1 >= PageCount)
            return;
        await LoadPageAsync(PageIndex + 1).ConfigureAwait(true);
    }

    [RelayCommand]
    private async Task SaveJpegAsync()
    {
        if (!_previewSession.TrySnapshotSave(out var jobId, out var pageId, out var sequence, out var jpeg))
        {
            Error = "当前页尚未加载完成，无法保存。";
            return;
        }

        var path = await _dialogs.PickSaveJpegAsync($"scan-{sequence:000}.jpg").ConfigureAwait(true);
        if (string.IsNullOrEmpty(path))
            return;
        if (!_previewSession.TrySnapshotSave(out var jobId2, out var pageId2, out var sequence2, out var jpeg2) ||
            jobId != jobId2 || pageId != pageId2 || sequence != sequence2)
        {
            Error = "预览已切换，未写入文件，以免保存错误页面。";
            return;
        }

        try
        {
            await File.WriteAllBytesAsync(path, jpeg2).ConfigureAwait(true);
            Progress = $"已保存第 {sequence2} 页 JPG：" + path;
        }
        catch (Exception ex)
        {
            Error = FormatError(ex);
        }
    }

    private void OnWatchState(WatchState state)
    {
        WatchState = state;
        ConnectionLabel = UiText.WatchState(state);
        if (state is WatchState.Degraded)
            Progress = "通知中断，正在自动重连。可点刷新核对任务。";
        if (state is WatchState.Disconnected)
            Error = "与本机服务的通知已断开。已提交任务仍会继续；点「重连」可恢复桌面。";
        if (state is WatchState.Connected)
        {
            if (Error?.Contains("通知") == true)
                Error = null;
            _ = RecoverAfterReconnectAsync();
        }
    }

    private async Task RecoverAfterReconnectAsync()
    {
        await RefreshAllAsync().ConfigureAwait(true);
        if (_previewJobId is { } jobId)
        {
            try
            {
                var job = await _client.GetJobAsync(JobKind.Scan, jobId, _cts.Token).ConfigureAwait(true);
                if (_previewJobId == job.JobId)
                    await ShowScanJobAsync(job, _cts.Token).ConfigureAwait(true);
            }
            catch (Exception ex)
            {
                Error = FormatError(ex);
            }
        }
    }

    private async Task OnEventAsync(JobEvent evt)
    {
        try
        {
            await ReloadJobsAsync(_cts.Token).ConfigureAwait(true);
            if (evt.Type == JobEventTypes.ScanPageCompleted &&
                _previewJobId is not null && evt.JobId == _previewJobId)
            {
                var job = await _client.GetJobAsync(JobKind.Scan, evt.JobId, _cts.Token).ConfigureAwait(true);
                if (_previewJobId != job.JobId)
                    return;
                await ShowScanJobAsync(job, _cts.Token).ConfigureAwait(true);
            }
        }
        catch (Exception ex)
        {
            Error = FormatError(ex);
        }
    }

    private void ApplyDevices(IReadOnlyList<DeviceDto> list)
    {
        var selectedId = SelectedDevice?.DeviceId;
        Devices.Clear();
        foreach (var group in list.Select(d => new DeviceRow(d)).GroupBy(d => d.Group))
        {
            foreach (var row in group)
                Devices.Add(row);
        }

        SelectedDevice = Devices.FirstOrDefault(d => d.DeviceId == selectedId);
        RefreshHint();
    }

    private void RefreshHint()
    {
        var all = Devices.Select(d => d.Device).ToList();
        var mode = Tab == "print" ? "print" : "scan";
        DeviceHint = UiText.DeviceHint(SelectedDevice?.Device, all, mode);
        DeviceHintWarn = SelectedDevice?.IsMock == true && all.Any(d => !d.Mock && d.DiscoveryOnly != true);
    }

    private async Task LoadCapabilitiesAsync()
    {
        var device = SelectedDevice;
        var generation = Interlocked.Increment(ref _capabilitiesGeneration);
        CapabilitiesReady = false;
        Capabilities = null;
        _capabilitiesDeviceId = device?.DeviceId;
        DpiChoices.Clear();
        ColorChoices.Clear();
        SourceChoices.Clear();
        TrayChoices.Clear();
        CanToggleDuplex = false;
        CanToggleColor = false;
        CopiesMin = 1;
        CopiesMax = 1;
        ScanBlockReason = device is null ? "请先手选设备" : "设备能力加载中，请稍候";
        PrintBlockReason = device is null ? "请先手选设备" : "设备能力加载中，请稍候";
        NotifySubmitState();
        if (device is null)
            return;

        try
        {
            var caps = await _client.GetCapabilitiesAsync(device.DeviceId, _cts.Token).ConfigureAwait(true);
            if (generation != Volatile.Read(ref _capabilitiesGeneration) ||
                SelectedDevice?.DeviceId != device.DeviceId)
                return;

            Capabilities = caps;
            _capabilitiesDeviceId = device.DeviceId;
            ApplyScanChoices();
            ApplyPrintChoices();
            CapabilitiesReady = true;
            NotifySubmitState();
        }
        catch (Exception ex)
        {
            if (generation != Volatile.Read(ref _capabilitiesGeneration) ||
                SelectedDevice?.DeviceId != device.DeviceId)
                return;
            CapabilitiesReady = false;
            ScanBlockReason = FormatError(ex);
            PrintBlockReason = ScanBlockReason;
            Error = ScanBlockReason;
            NotifySubmitState();
        }
    }

    private void ApplyScanChoices()
    {
        if (Capabilities is null || SelectedDevice is null)
            return;
        var choices = DeviceChoices.ForScan(Capabilities, SelectedDevice.IsMock, PaperSource);
        _applyingChoices = true;
        try
        {
            Replace(DpiChoices, choices.Dpi.Select(d => new ChoiceOption(d.ToString(), UiText.Dpi(d))));
            Replace(ColorChoices, choices.ColorModes.Select(v => new ChoiceOption(v, UiText.Protocol(v))));
            Replace(SourceChoices, choices.PaperSources.Select(v => new ChoiceOption(v, UiText.Protocol(v))));
            PaperSource = choices.PaperSource;
            Dpi = DeviceChoices.PickDpi(Dpi, choices.Dpi, 300);
            ColorMode = DeviceChoices.PickFrom(ColorMode, choices.ColorModes, "grayscale");
            SelectedDpi = DpiChoices.FirstOrDefault(o => o.Value == Dpi?.ToString());
            SelectedColor = ColorChoices.FirstOrDefault(o => o.Value == ColorMode);
            SelectedSource = SourceChoices.FirstOrDefault(o => o.Value == PaperSource);
            if (Capabilities.JpegQualityRange is { } range)
                JpegQuality = Math.Clamp(JpegQuality, range.Min, range.Max);
        }
        finally
        {
            _applyingChoices = false;
        }
        ScanBlockReason = DeviceChoices.ScanBlockedReason(Capabilities, SelectedDevice.IsMock, PaperSource);
        NotifySubmitState();
    }

    private void ApplyPrintChoices()
    {
        if (Capabilities is null || SelectedDevice is null)
            return;
        var print = DeviceChoices.ForPrint(Capabilities, Copies, Duplex, Color, PaperTray);
        CopiesMin = print.CopiesMin;
        CopiesMax = print.CopiesMax;
        Copies = Math.Clamp(Copies <= 0 ? print.CopiesMin : Copies, print.CopiesMin, print.CopiesMax);
        CanToggleDuplex = print.CanToggleDuplex;
        CanToggleColor = print.CanToggleColor;
        Duplex = print.Duplex;
        Color = print.Color;
        _applyingChoices = true;
        try
        {
            Replace(TrayChoices, print.Trays.Select(v => new ChoiceOption(v, UiText.Tray(v))));
            PaperTray = print.PaperTray;
            SelectedTray = TrayChoices.FirstOrDefault(o => o.Value == PaperTray);
        }
        finally
        {
            _applyingChoices = false;
        }
        PrintBlockReason = Capabilities.PrintOptions is null && (Capabilities.PaperTrays is null || Capabilities.PaperTrays.Length == 0)
            ? (UiText.CanSubmitPrint(SelectedDevice.Device) ? "当前设备未报告打印能力" : null)
            : null;
        if (SelectedDevice.Device.DiscoveryOnly == true || SelectedDevice.Device.CanPrint == false)
            PrintBlockReason = "该设备不能提交打印";
        NotifySubmitState();
    }

    private void NotifySubmitState()
    {
        OnPropertyChanged(nameof(CanStartScan));
        OnPropertyChanged(nameof(CanStartPrint));
    }

    partial void OnBusyChanged(bool value) => NotifySubmitState();

    private async Task ReloadJobsAsync(CancellationToken ct)
    {
        var generation = Interlocked.Increment(ref _jobsGeneration);
        var scan = await _client.ListJobsAsync(JobKind.Scan, ct).ConfigureAwait(true);
        var print = await _client.ListJobsAsync(JobKind.Print, ct).ConfigureAwait(true);
        if (generation != Volatile.Read(ref _jobsGeneration))
            return;

        var selected = SelectedJob?.JobId;
        var rows = scan.Concat(print)
            .OrderByDescending(j => j.CreatedAt)
            .Select(j => new JobRow(j))
            .ToList();
        Jobs.Clear();
        foreach (var row in rows)
            Jobs.Add(row);
        SelectedJob = Jobs.FirstOrDefault(j => j.JobId == selected) ?? Jobs.FirstOrDefault();
        Progress = JobProgress.Banner(rows, _previewJobId);
    }

    private async Task ShowScanJobAsync(JobDto job, CancellationToken ct)
    {
        var gen = _previewSession.Begin(job.JobId);
        _previewJobId = job.JobId;
        var pages = await _client.GetPagesAsync(job.JobId, ct).ConfigureAwait(true);
        if (gen != _previewSession.Generation || _previewJobId != job.JobId)
            return;

        _pages = pages;
        PageCount = _pages.Count;
        PreviewCaption = PageCount == 0
            ? $"扫描{UiText.JobStatus(job.Status)}，尚无页面"
            : $"扫描{UiText.JobStatus(job.Status)} · {PageCount} 页";
        if (PageCount == 0)
        {
            Preview?.Dispose();
            Preview = null;
            _currentJpeg = null;
            UpdatePageFlags();
            return;
        }

        var index = Math.Clamp(PageIndex, 0, PageCount - 1);
        if (job.Status is JobStatuses.Running or JobStatuses.Accepted)
            index = PageCount - 1;
        await LoadPageAsync(index).ConfigureAwait(true);
    }

    private async Task LoadPageAsync(int index)
    {
        if (_previewJobId is null || index < 0 || index >= _pages.Count)
            return;
        var jobId = _previewJobId;
        var page = _pages[index];
        var gen = _previewSession.BeginPage(jobId, page.PageId, page.Sequence);
        PageIndex = index;
        PageCount = _pages.Count;
        CanSaveJpeg = false;
        var bytes = await _client.GetPageAsync(jobId, page.PageId, _cts.Token).ConfigureAwait(true);
        if (!_previewSession.TryCommit(gen, jobId, page.PageId, page.Sequence, bytes))
            return;

        _currentJpeg = bytes;
        PageIndex = index;
        PageCount = _pages.Count;
        PreviewCaption = $"第 {index + 1} / {PageCount} 页";
        using var stream = new MemoryStream(bytes);
        var bmp = new Bitmap(stream);
        var old = Preview;
        Preview = bmp;
        old?.Dispose();
        UpdatePageFlags();
    }

    private void UpdatePageFlags()
    {
        CanPrevPage = PageIndex > 0 && PageCount > 0;
        CanNextPage = PageIndex + 1 < PageCount;
        CanSaveJpeg = _currentJpeg is { Length: > 0 };
    }

    private async Task RunAsync(string progress, Func<CancellationToken, Task> work)
    {
        if (Busy)
            return;
        Busy = true;
        Progress = progress;
        Error = null;
        var cts = _cts;
        try
        {
            await work(cts.Token).ConfigureAwait(true);
        }
        catch (OperationCanceledException)
        {
            Progress = "已取消";
        }
        catch (Exception ex)
        {
            Error = FormatError(ex) + " 可点刷新或重连后重试。";
        }
        finally
        {
            Busy = false;
            if (!cts.IsCancellationRequested)
            {
                try { await ReloadJobsAsync(cts.Token).ConfigureAwait(true); }
                catch { /* keep last progress; next refresh will replace */ }
            }
        }
    }

    private static void Replace<T>(ObservableCollection<T> target, IEnumerable<T> items)
    {
        target.Clear();
        foreach (var item in items)
            target.Add(item);
    }

    private static string FormatError(Exception ex) => ex switch
    {
        OtpException otp => $"{otp.Message}（{otp.Code}）",
        HttpRequestException => "无法连接本机服务。请确认服务仍在运行（退出桌面不会停止后台任务）。",
        _ => ex.Message,
    };

    public async ValueTask DisposeAsync()
    {
        _watch?.Dispose();
        _cts.Cancel();
        _cts.Dispose();
        Preview?.Dispose();
        await _client.DisposeAsync().ConfigureAwait(false);
    }
}
