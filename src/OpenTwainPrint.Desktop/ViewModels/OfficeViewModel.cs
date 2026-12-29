using System.Collections.ObjectModel;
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
    private bool _disposed;

    public OfficeViewModel(IAgentClient client, IDesktopDialogs dialogs)
        : this(client, dialogs, OverprintPdfPicker.PickAsync) { }

    internal OfficeViewModel(IAgentClient client, IDesktopDialogs dialogs, Func<Task<IReadOnlyList<string>>> pickOverprintPdf)
    {
        _client = client;
        _dialogs = dialogs;
        _pickOverprintPdf = pickOverprintPdf;
        ScanViewer.PageRequested += LoadScanViewerPageAsync;
        PrintViewer.PageRequested += LoadPrintSheetAsync;
        SelectedPageRange = PageRangeChoices[0];
        SelectedOrientation = OrientationChoices[0];
        SelectedNUp = NUpChoices[0];
        SelectedScaling = ScalingChoices[0];
    }

    public DocumentViewerModel ScanViewer { get; } = new();
    public DocumentViewerModel PrintViewer { get; } = new()
    {
        RotationLabel = "旋转预览",
        RotationHint = "仅旋转预览，打印方向在左侧设置",
    };
    public ObservableCollection<ChoiceOption> PageRangeChoices { get; } =
        [new("all", "全部"), new("current", "当前页"), new("custom", "自定义")];
    public ObservableCollection<ChoiceOption> OrientationChoices { get; } =
        [new("portrait", "纵向"), new("landscape", "横向")];
    public ObservableCollection<ChoiceOption> NUpChoices { get; } =
        [new("1", "每张 1 页"), new("2", "每张 2 页"), new("4", "每张 4 页"), new("6", "每张 6 页"), new("9", "每张 9 页")];

    public ObservableCollection<DeviceRow> Devices { get; } = [];
    public ObservableCollection<JobRow> Jobs { get; } = [];
    public ObservableCollection<ChoiceOption> DpiChoices { get; } = [];
    public ObservableCollection<ChoiceOption> ColorChoices { get; } = [];
    public ObservableCollection<ChoiceOption> SourceChoices { get; } = [];
    public ObservableCollection<ChoiceOption> TrayChoices { get; } = [];
    public ObservableCollection<ChoiceOption> ScanSizeChoices { get; } = [];
    public ObservableCollection<ChoiceOption> PrintSizeChoices { get; } = [];
    public IReadOnlyList<ChoiceOption> ScalingChoices { get; } =
        [new("fit", "适合纸张"), new("none", "原始大小")];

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
    [ObservableProperty] private ChoiceOption? _selectedScanSize;
    [ObservableProperty] private ChoiceOption? _selectedPrintSize;
    [ObservableProperty] private ChoiceOption? _selectedScaling;
    [ObservableProperty] private ChoiceOption? _selectedPageRange;
    [ObservableProperty] private ChoiceOption? _selectedOrientation;
    [ObservableProperty] private ChoiceOption? _selectedNUp;
    [ObservableProperty] private string _customPageRange = "";
    [ObservableProperty] private bool _showCustomRange;
    private int _copies = 1;
    public int Copies
    {
        get => _copies;
        set
        {
            var min = Math.Max(1, CopiesMin);
            var max = Math.Max(min, CopiesMax);
            var next = value < min ? min : Math.Min(value, max);
            if (SetProperty(ref _copies, next))
                SyncBindables();
        }
    }

    [RelayCommand(CanExecute = nameof(CanDecreaseCopies))]
    private void DecreaseCopies() => Copies--;

    [RelayCommand(CanExecute = nameof(CanIncreaseCopies))]
    private void IncreaseCopies() => Copies++;
    [ObservableProperty] private bool _duplex;
    [ObservableProperty] private bool _color = true;
    [ObservableProperty] private string _pdfName = "未选择文件";
    [ObservableProperty] private JobRow? _selectedJob;
    [ObservableProperty] private string _agentUrlText = "";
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
    private bool _suppressDeviceMemory;
    private IReadOnlyList<DeviceDto> _catalog = [];
    private string? _scanDeviceId;
    private string? _printDeviceId;
    private readonly Dictionary<string, string> _scanSources = new(StringComparer.Ordinal);
    private readonly Dictionary<(string DeviceId, string Source), string> _scanSizes = [];
    private readonly Dictionary<string, string> _printSizes = new(StringComparer.Ordinal);

    [ObservableProperty] private bool _hasPdf;
    [ObservableProperty] private bool _isMockDevice;
    [ObservableProperty] private string _nextStep = "请选择扫描仪，放好纸后再扫描";
    [ObservableProperty] private string _pdfActionLabel = "选择文件";
    [ObservableProperty] private string _printSummary = "";
    [ObservableProperty] private bool _hasJobs;
    [ObservableProperty] private DeviceDto? _deviceStatus;
    [ObservableProperty] private string _deviceStatusSummary = "";
    [ObservableProperty] private string _appVersion = "";
    [ObservableProperty] private AppUpdateCheckDto? _update;
    [ObservableProperty] private bool _updateBusy;
    public bool UpdateAvailable => Update?.UpdateAvailable == true;
    public string UpdateLabel => Update switch
    {
        { UpdateAvailable: true, LatestVersion: { } latest } => $"可更新到 {latest}",
        { Status: "current" } => AppVersion.Length == 0 ? "已是最新" : $"{AppVersion} · 已是最新",
        { Status: "busy" } => "有任务进行中，暂缓升级",
        { Status: "unavailable" } => "暂时查不到新版本",
        { Status: "none" } => "还没有正式发行包",
        _ => AppVersion.Length == 0 ? "检查更新" : AppVersion,
    };

    public string UpdateHint => Update switch
    {
        { BusyBlocked: true } => "请等扫描或打印结束后再升级。升级会关掉当前窗口，由安装程序替换文件后自动再启动。",
        { UpdateAvailable: true, LatestVersion: { } latest } =>
            $"发现 {latest}。将下载安装包并校验 SHA256，再静默覆盖当前用户安装。进行中的任务会中断。",
        _ => "从 GitHub Releases 检查同一平台、同一完整/无窗口包。",
    };
    [ObservableProperty] private IReadOnlyList<string> _deviceStatusDetails = [];
    [ObservableProperty] private bool _deviceNeedsAttention;
    [ObservableProperty] private bool _deviceIsOnline;
    [ObservableProperty] private bool _hasDeviceStatusDetails;
    private int _statusGeneration;
    [ObservableProperty] private PrintTrackingDto? _printTracking;
    private CancellationTokenSource? _trackingSession;
    private bool _trackingInFlight;
    private bool _trackingUnsupported;
    private int _trackingSoftFailures;
    private string? _trackedJobId;
    private bool _suppressJobSelection;

    public bool IsScanTab => Tab == "scan";
    public bool IsPrintTab => Tab == "print";
    public bool IsJobsTab => Tab == "jobs";
    public bool IsOverprint => IsPrintTab && OverprintMode;
    public bool IsPlainPrint => IsPrintTab && !OverprintMode;
    public bool CanStartScan => IsScanTab && !Busy && CapabilitiesReady && ScanBlockReason is null &&
        SelectedScanSize is not null && UiText.CanSubmitScan(SelectedDevice?.Device);
    public bool CanStartPrint => IsPlainPrint && CanSubmitPrintDocument;
    private bool CanSubmitPrintDocument => !Busy && HasPdf && CapabilitiesReady && !PrintPreviewPending &&
        PrintPreviewError is null && _renderedLayout is not null && PrintBlockReason is null &&
        SelectedPrintSize is not null && UiText.CanSubmitPrint(SelectedDevice?.Device);

    partial void OnTabChanged(string value)
    {
        OnPropertyChanged(nameof(IsScanTab));
        OnPropertyChanged(nameof(IsPrintTab));
        OnPropertyChanged(nameof(IsJobsTab));
        OnPropertyChanged(nameof(IsOverprint));
        OnPropertyChanged(nameof(IsPlainPrint));
        Error = null;
        if (!IsPrintTab)
        {
            ClosePrintSettings();
            _ = ResetPrintSessionAsync();
            RestorePlainPrintSettings();
        }
        RebuildDeviceList();
        RefreshProgress();
        ApplyStatusCopy();
    }

    partial void OnSelectedJobChanged(JobRow? value)
    {
        if (_suppressJobSelection)
            return;
        if (value?.JobId != _trackedJobId)
            CollapsePrintTracking();
    }

    partial void OnSelectedDeviceChanged(DeviceRow? value)
    {
        PageLimit = Brightness = Contrast = 0;
        SkipBlankPages = AutoDeskew = AutoCrop = false;
        OffsetX = OffsetY = 0;
        if (!_suppressDeviceMemory)
        {
            if (IsScanTab)
                _scanDeviceId = value?.DeviceId;
            else if (IsPrintTab)
                _printDeviceId = value?.DeviceId;
        }
        RefreshHint();
        _ = LoadCapabilitiesAsync();
        RestartStatusPolling();
        SyncBindables();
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
        if (IsScanTab && SelectedDevice is { } device && SourceChoices.Contains(value))
            _scanSources[device.DeviceId] = value.Value;
        PaperSource = value.Value;
    }

    partial void OnSelectedTrayChanged(ChoiceOption? value)
    {
        if (value is null || _applyingChoices)
            return;
        PaperTray = value.Value;
        SyncBindables();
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
    private async Task CheckUpdateAsync()
    {
        if (UpdateBusy)
            return;
        UpdateBusy = true;
        try
        {
            AppVersion = (await _client.VersionAsync(_cts.Token).ConfigureAwait(true)).Version;
            Update = await _client.CheckUpdateAsync(_cts.Token).ConfigureAwait(true);
            OnPropertyChanged(nameof(UpdateAvailable));
            OnPropertyChanged(nameof(UpdateLabel));
            OnPropertyChanged(nameof(UpdateHint));
        }
        catch (Exception ex)
        {
            Error = FormatError(ex);
        }
        finally
        {
            UpdateBusy = false;
        }
    }

    [RelayCommand]
    private async Task ApplyUpdateAsync()
    {
        if (UpdateBusy)
            return;
        if (!await _dialogs.ConfirmAsync("安装更新", UpdateHint + "\n\n确认现在下载并安装？").ConfigureAwait(true))
            return;
        UpdateBusy = true;
        try
        {
            var result = await _client.ApplyUpdateAsync(_cts.Token).ConfigureAwait(true);
            if (result.Started)
                await _dialogs.AlertAsync("正在安装", "安装程序已启动。完成后 Agent 会再拉起，请稍候。").ConfigureAwait(true);
            else if (result.Status == "busy")
                Error = "有扫描或打印任务进行中，请完成或取消后再升级。";
            else if (result.Status == "missing-hash" || result.Status == "hash-mismatch")
                Error = "发行包校验失败，未安装。请稍后重试或到 GitHub Releases 手动下载。";
            else if (result.Status == "unsupported-platform")
                Error = "当前平台不支持自动覆盖安装，请手动下载发行包。";
            else
                Error = "没有可安装的更新。";
            Update = await _client.GetUpdateAsync(_cts.Token).ConfigureAwait(true);
            OnPropertyChanged(nameof(UpdateAvailable));
            OnPropertyChanged(nameof(UpdateLabel));
            OnPropertyChanged(nameof(UpdateHint));
        }
        catch (Exception ex)
        {
            Error = FormatError(ex);
        }
        finally
        {
            UpdateBusy = false;
        }
    }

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
                try
                {
                    AppVersion = (await _client.VersionAsync(ct).ConfigureAwait(true)).Version;
                    Update ??= await _client.GetUpdateAsync(ct).ConfigureAwait(true);
                    OnPropertyChanged(nameof(UpdateAvailable));
                    OnPropertyChanged(nameof(UpdateLabel));
                    OnPropertyChanged(nameof(UpdateHint));
                }
                catch
                {
                    // Version/update endpoints are optional on older Agents.
                }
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

    [RelayCommand(CanExecute = nameof(CanStartScan))]
    private async Task StartScanAsync()
    {
        if (!IsScanTab || Busy)
            return;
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

        var scanSizeName = SelectedScanSize?.Value;
        if (string.IsNullOrEmpty(scanSizeName))
        {
            Error = "请选择扫描纸型。";
            return;
        }

        var generation = _capabilitiesGeneration;
        var options = new ScanOptions
        {
            DeviceId = device.DeviceId,
            Dpi = Dpi,
            ColorMode = ColorMode,
            PaperSource = PaperSource,
            PageSize = ShowCustomScan ? new ScanPageSize { WidthMm = (double)ScanWidth, HeightMm = (double)ScanHeight }
                : new ScanPageSize { Name = scanSizeName },
            PageLimit = HasLimit && PageLimit > 0 ? PageLimit : null,
            Brightness = HasEnhancements ? Brightness : null,
            Contrast = HasEnhancements ? Contrast : null,
            AutoDeskew = Capabilities.ScanControls?.AutoDeskew == true ? AutoDeskew : null,
            AutoCrop = Capabilities.ScanControls?.AutoCrop == true ? AutoCrop : null,
            SkipBlankPages = Capabilities.ScanControls?.SkipBlankPages == true ? SkipBlankPages : null,
            Format = "jpeg",
            JpegQuality = JpegQuality,
        };
        if (!device.Mock)
        {
            var ok = await _dialogs.ConfirmAsync(
                "开始扫描",
                $"将使用「{device.Name}」扫描。\n纸型 {(ShowCustomScan ? $"{ScanWidth} × {ScanHeight} mm" : SelectedScanSize!.Label)}，{UiText.Dpi(Dpi ?? 0)}，{UiText.Protocol(ColorMode)}，{UiText.Protocol(PaperSource)}。\n{(options.PageLimit is int n ? $"最多保存 {n} 面。" : "")}{(options.SkipBlankPages == true ? "已开启跳过空白页，请核对页序。" : "")}请确认纸张已就位。是否继续？").ConfigureAwait(true);
            if (!ok || !CanStartScan || generation != _capabilitiesGeneration)
                return;
        }

        await RunAsync(device.Mock ? "正在提交模拟扫描…" : "正在提交扫描…", async ct =>
        {
            var job = await _client.ScanAsync(options, cancellationToken: ct).ConfigureAwait(true);
            await ShowScanJobAsync(job, ct).ConfigureAwait(true);
            await ReloadJobsAsync(ct).ConfigureAwait(true);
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
    private async Task DeleteJobAsync(JobRow? row)
    {
        row ??= SelectedJob;
        if (row is null || !row.CanDelete)
            return;
        var kindLabel = row.Job.Kind == JobKinds.Print ? "打印" : "扫描";
        var ok = await _dialogs.ConfirmAsync(
            "删除任务记录",
            $"将从本机删除这条{kindLabel}记录及其扫描页/打印文件，无法恢复。是否删除？").ConfigureAwait(true);
        if (!ok || !row.CanDelete)
            return;
        var kind = row.Job.Kind == JobKinds.Print ? JobKind.Print : JobKind.Scan;
        var jobId = row.JobId;
        await RunAsync("正在删除…", async ct =>
        {
            await _client.DeleteJobAsync(kind, jobId, ct).ConfigureAwait(true);
            if (_previewJobId == jobId)
                ClearScanPreview();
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
            if (_trackedJobId == row.JobId)
                await RefreshPrintTrackingAsync().ConfigureAwait(true);
        }).ConfigureAwait(true);
    }

    [RelayCommand]
    private void TrackPrintJob(JobRow? row)
    {
        if (_disposed || row is not { CanTrack: true })
            return;
        if (_trackedJobId == row.JobId)
        {
            _ = RefreshPrintTrackingAsync();
            return;
        }
        CollapsePrintTracking();
        SelectedJob = row;
        _trackedJobId = row.JobId;
        _trackingSession = CancellationTokenSource.CreateLinkedTokenSource(_cts.Token);
        ApplyTrackingCopy();
        _ = PollPrintTrackingAsync(row.JobId, _trackingSession.Token);
    }

    [RelayCommand]
    private void CollapsePrintTracking()
    {
        var session = _trackingSession;
        _trackingSession = null;
        _trackedJobId = null;
        _trackingInFlight = false;
        _trackingUnsupported = false;
        _trackingSoftFailures = 0;
        session?.Cancel();
        session?.Dispose();
        PrintTracking = null;
        ApplyTrackingCopy();
    }

    [RelayCommand]
    private Task RefreshPrintTrackingAsync() =>
        _trackedJobId is { } jobId && _trackingSession is { } session
            ? FetchPrintTrackingAsync(jobId, session.Token)
            : Task.CompletedTask;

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
            catch (OtpException ex) when (ex.Code == "job.notFound")
            {
                if (_previewJobId == jobId)
                    ClearScanPreview();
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
            if (evt.Type is JobEventTypes.ScanJobDeleted or JobEventTypes.PrintJobDeleted &&
                _previewJobId == evt.JobId)
                ClearScanPreview();
            await ReloadJobsAsync(_cts.Token).ConfigureAwait(true);
            if (evt.Type is JobEventTypes.ScanPageCompleted or JobEventTypes.ScanJobStatusChanged &&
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
        _catalog = list;
        RebuildDeviceList();
    }

    private void RebuildDeviceList()
    {
        var remembered = IsPrintTab ? _printDeviceId : IsScanTab ? _scanDeviceId : null;
        var filtered = TabDevices.ForTab(_catalog, Tab);
        _suppressDeviceMemory = true;
        try
        {
            Devices.Clear();
            foreach (var d in filtered)
                Devices.Add(new DeviceRow(d));
            SelectedDevice = Devices.FirstOrDefault(d => d.DeviceId == remembered);
        }
        finally
        {
            _suppressDeviceMemory = false;
        }
        RefreshHint();
        NotifySubmitState();
        SyncBindables();
    }

    private void RefreshHint()
    {
        var visible = Devices.Select(d => d.Device).ToList();
        var mode = Tab == "print" ? "print" : "scan";
        DeviceHint = UiText.DeviceHint(SelectedDevice?.Device, visible, mode);
        DeviceHintWarn = SelectedDevice?.IsMock == true && visible.Any(d => !d.Mock && d.DiscoveryOnly != true);
        SyncBindables();
    }

    private void SyncBindables()
    {
        IsMockDevice = SelectedDevice?.IsMock == true;
        PdfActionLabel = OverprintMode ? (HasPdf ? "更换批阅痕迹 PDF" : "选择批阅痕迹 PDF") :
            (HasPdf ? "更换文件" : "选择 PDF、JPG 或 PNG");
        ShowCustomRange = SelectedPageRange?.Value == "custom";
        NextStep = UiText.NextStep(Tab, SelectedDevice?.Device, HasPdf, CapabilitiesReady, ScanBlockReason, PrintBlockReason);
        PrintSummary = BuildPrintSummary();
        MorePrintSummary = BuildMorePrintSummary();
        MoreScanSummary = BuildMoreScanSummary();
        CalibrationHint = HasActiveOffset ? $"已生效偏移 X {OffsetX:0.##} / Y {OffsetY:0.##} mm" : "未设偏移";
        OnPropertyChanged(nameof(CanChangeCopies));
        OnPropertyChanged(nameof(CopiesHint));
        OnPropertyChanged(nameof(CanDecreaseCopies));
        OnPropertyChanged(nameof(CanIncreaseCopies));
        OnPropertyChanged(nameof(HasActiveOffset));
        DecreaseCopiesCommand.NotifyCanExecuteChanged();
        IncreaseCopiesCommand.NotifyCanExecuteChanged();
        NotifySubmitState();
    }

    public bool CanChangeCopies => CapabilitiesReady && CopiesMax > CopiesMin;
    public bool CanDecreaseCopies => CanChangeCopies && Copies > CopiesMin;
    public bool CanIncreaseCopies => CanChangeCopies && Copies < CopiesMax;
    public bool HasActiveOffset => OffsetX != 0 || OffsetY != 0;

    public string? CopiesHint => CapabilitiesReady && CopiesMax <= CopiesMin
        ? "当前打印机仅支持 1 份（驱动上限），无法增减"
        : null;

    private async Task LoadCapabilitiesAsync()
    {
        var device = SelectedDevice;
        var generation = Interlocked.Increment(ref _capabilitiesGeneration);
        CapabilitiesReady = false;
        Capabilities = null;
        _capabilitiesDeviceId = device?.DeviceId;
        ShowLibrary(null);
        DpiChoices.Clear();
        ColorChoices.Clear();
        SourceChoices.Clear();
        TrayChoices.Clear();
        ScanSizeChoices.Clear();
        PrintSizeChoices.Clear();
        SelectedDpi = null;
        SelectedColor = null;
        SelectedSource = null;
        SelectedScanSize = null;
        SelectedTray = null;
        SelectedPrintSize = null;
        CanToggleDuplex = false;
        CanToggleColor = false;
        ScanBlockReason = null;
        PrintBlockReason = null;
        if (device is null)
        {
            CopiesMin = 1;
            CopiesMax = 1;
            Copies = 1;
        }
        SyncBindables();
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
            if (IsScanTab)
            {
                _applyingChoices = true;
                PaperSource = _scanSources.GetValueOrDefault(device.DeviceId);
                _applyingChoices = false;
                ApplyScanChoices();
            }
            else if (IsPrintTab)
            {
                ApplyPrintChoices();
            }
            CapabilitiesReady = true;
            SyncBindables();
            await ManagePresetsAsync("read");
        }
        catch (Exception ex)
        {
            if (generation != Volatile.Read(ref _capabilitiesGeneration) ||
                SelectedDevice?.DeviceId != device.DeviceId)
                return;
            CapabilitiesReady = false;
            CopiesMin = 1;
            CopiesMax = 1;
            Copies = 1;
            ScanBlockReason = FormatError(ex);
            PrintBlockReason = ScanBlockReason;
            Error = ScanBlockReason;
            SyncBindables();
        }
    }

    private void ApplyScanChoices()
    {
        if (!IsScanTab || Capabilities is null || SelectedDevice is not { } device)
            return;
        var choices = DeviceChoices.ForScan(Capabilities, device.IsMock, PaperSource);
        _applyingChoices = true;
        try
        {
            Replace(DpiChoices, choices.Dpi.Select(d => new ChoiceOption(d.ToString(), UiText.Dpi(d))));
            Replace(ColorChoices, choices.ColorModes.Select(v => new ChoiceOption(v, UiText.Protocol(v))));
            Replace(SourceChoices, choices.PaperSources.Select(v => new ChoiceOption(v, UiText.Protocol(v))));
            Replace(ScanSizeChoices, choices.PageSizes.Select(s => new ChoiceOption(s.Name, s.Label)));
            PaperSource = choices.PaperSource;
            Dpi = DeviceChoices.PickDpi(Dpi, choices.Dpi, 300);
            ColorMode = DeviceChoices.PickFrom(ColorMode, choices.ColorModes, "grayscale");
            var rememberedSize = _scanSizes.GetValueOrDefault((device.DeviceId, choices.PaperSource));
            var scanSize = DeviceChoices.PickScanSize(rememberedSize, choices.PageSizes);
            SelectedDpi = DpiChoices.FirstOrDefault(o => o.Value == Dpi?.ToString());
            SelectedColor = ColorChoices.FirstOrDefault(o => o.Value == ColorMode);
            SelectedSource = SourceChoices.FirstOrDefault(o => o.Value == PaperSource);
            SelectedScanSize = scanSize is null ? null : ScanSizeChoices.FirstOrDefault(o => o.Value == scanSize.Name);
            if (Capabilities.JpegQualityRange is { } range)
                JpegQuality = Math.Clamp(JpegQuality, range.Min, range.Max);
        }
        finally
        {
            _applyingChoices = false;
        }
        RefreshScanParameters();
        SyncBindables();
    }

    private void ApplyPrintChoices()
    {
        if (!IsPrintTab || Capabilities is null || SelectedDevice is not { } device)
            return;
        var print = DeviceChoices.ForPrint(Capabilities, Copies, Duplex, Color, PaperTray,
            _printSizes.GetValueOrDefault(device.DeviceId), "none");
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
            Replace(EdgeChoices, (Capabilities.PrintOptions?.DuplexEdges ?? []).Select(edge =>
                new ChoiceOption(edge, edge == "shortEdge" ? "短边翻转" : "长边翻转")));
            SelectedEdge = EdgeChoices.FirstOrDefault();
            OnPropertyChanged(nameof(ShowEdge));
            Replace(TrayChoices, print.Trays.Select(v => new ChoiceOption(v, UiText.Tray(v))));
            Replace(PrintSizeChoices, print.Sizes.Select(s => new ChoiceOption(s.Key, s.Label)));
            PaperTray = print.PaperTray;
            SelectedTray = TrayChoices.FirstOrDefault(o => o.Value == PaperTray);
            SelectedPrintSize = print.Size is null ? null : PrintSizeChoices.FirstOrDefault(o => o.Value == print.Size.Key);
        }
        finally
        {
            _applyingChoices = false;
        }
        PrintBlockReason = DeviceChoices.PrintBlockedReason(Capabilities, SelectedDevice.Device);
        SyncBindables();
        QueuePrintPreview();
    }

    private void NotifySubmitState()
    {
        OnPropertyChanged(nameof(CanStartScan));
        OnPropertyChanged(nameof(CanStartPrint));
        StartScanCommand.NotifyCanExecuteChanged();
        StartPrintCommand.NotifyCanExecuteChanged();
        OnPropertyChanged(nameof(OverprintDeviceUnsupported));
        OnPropertyChanged(nameof(CanCalibrateOverprint));
        OnPropertyChanged(nameof(CanStartOverprint));
        StartOverprintCommand.NotifyCanExecuteChanged();
        OnPropertyChanged(nameof(ShowPrintOptions));
        OnPropertyChanged(nameof(PrintActionLabel));
        OnPropertyChanged(nameof(CanUsePrintAction));
        OnPropertyChanged(nameof(PrintActionHint));
    }

    partial void OnBusyChanged(bool value) => NotifySubmitState();
    partial void OnSelectedScanSizeChanged(ChoiceOption? value)
    {
        if (!_applyingChoices && IsScanTab && SelectedDevice is { } device && PaperSource is { } source &&
            value is not null && ScanSizeChoices.Contains(value))
            _scanSizes[(device.DeviceId, source)] = value.Value;
        RefreshScanParameters();
    }

    private async Task ReloadJobsAsync(CancellationToken ct)
    {
        var generation = Interlocked.Increment(ref _jobsGeneration);
        var scan = await _client.ListJobsAsync(JobKind.Scan, ct).ConfigureAwait(true);
        var print = await _client.ListJobsAsync(JobKind.Print, ct).ConfigureAwait(true);
        if (generation != Volatile.Read(ref _jobsGeneration))
            return;

        var selected = SelectedJob?.JobId;
        ReplaceJobs(scan.Concat(print).OrderByDescending(j => j.CreatedAt).ToList(), selected);
        RefreshProgress();
    }

    private void RefreshProgress()
    {
        var kind = Tab switch
        {
            "print" => JobKinds.Print,
            "scan" => JobKinds.Scan,
            _ => null,
        };
        Progress = JobProgress.Banner(Jobs, _previewJobId, kind);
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
        HttpRequestException => "无法连接本机服务。请确认服务仍在运行（关闭窗口不会停止后台任务）。",
        _ => ex.Message,
    };

    private void RestartStatusPolling()
    {
        var device = SelectedDevice?.Device;
        var generation = Interlocked.Increment(ref _statusGeneration);
        if (device is null || DeviceStatus?.DeviceId != device.DeviceId)
            DeviceStatus = null;
        ApplyStatusCopy();
        if (device is null)
            return;

        _ = PollDeviceStatusAsync(device.DeviceId, generation);
    }

    private async Task PollDeviceStatusAsync(string deviceId, int generation)
    {
        while (!_disposed && generation == Volatile.Read(ref _statusGeneration))
        {
            try
            {
                var snapshot = await _client.GetDeviceStatusAsync(deviceId, _cts.Token).ConfigureAwait(true);
                if (generation != Volatile.Read(ref _statusGeneration) || SelectedDevice?.DeviceId != deviceId)
                    return;
                if (snapshot.DeviceId != deviceId)
                    MarkCurrentStatusStale(deviceId);
                else
                    DeviceStatus = snapshot;
            }
            catch (OperationCanceledException) when (_cts.IsCancellationRequested)
            {
                return;
            }
            catch (OtpException ex) when (ex.Status is 404 or 405)
            {
                if (generation != Volatile.Read(ref _statusGeneration) || SelectedDevice?.DeviceId != deviceId)
                    return;
                DeviceStatus = null;
                ApplyStatusCopy();
                return;
            }
            catch (Exception) when (!_cts.IsCancellationRequested)
            {
                if (generation != Volatile.Read(ref _statusGeneration) || SelectedDevice?.DeviceId != deviceId)
                    return;
                MarkCurrentStatusStale(deviceId);
            }

            if (generation != Volatile.Read(ref _statusGeneration))
                return;
            ApplyStatusCopy();
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(4), _cts.Token).ConfigureAwait(true);
            }
            catch (OperationCanceledException) when (_cts.IsCancellationRequested)
            {
                return;
            }
        }
    }

    private async Task PollPrintTrackingAsync(string jobId, CancellationToken token)
    {
        try
        {
            while (!token.IsCancellationRequested)
            {
                await FetchPrintTrackingAsync(jobId, token).ConfigureAwait(true);
                if (token.IsCancellationRequested || TrackingPollFinished())
                    return;
                await Task.Delay(TimeSpan.FromMilliseconds(2500), token).ConfigureAwait(true);
                if (TrackingPollFinished())
                    return;
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
    }

    private bool TrackingPollFinished() =>
        PrintTrackingText.ShouldStopPolling(PrintTracking, SelectedJob?.Job, _trackingUnsupported, _trackingSoftFailures);

    private async Task FetchPrintTrackingAsync(string jobId, CancellationToken token)
    {
        if (token.IsCancellationRequested || _trackingInFlight || _trackingUnsupported)
            return;
        _trackingInFlight = true;
        try
        {
            var snapshot = await _client.GetPrintTrackingAsync(jobId, token).ConfigureAwait(true);
            if (token.IsCancellationRequested)
                return;
            if (snapshot?.JobId != jobId || !PrintTrackingText.IsNewer(snapshot, PrintTracking))
            {
                MarkTrackingFailed();
                return;
            }
            _trackingSoftFailures = snapshot.State == PrintTrackingStates.Unknown ? _trackingSoftFailures + 1 : 0;
            PrintTracking = snapshot;
        }
        catch (OtpException ex) when (ex.Status is 404 or 405)
        {
            if (token.IsCancellationRequested)
                return;
            _trackingUnsupported = true;
            PrintTracking = PrintTrackingText.Unavailable(jobId);
        }
        catch (Exception)
        {
            if (!token.IsCancellationRequested)
                MarkTrackingFailed();
        }
        finally
        {
            if (!token.IsCancellationRequested)
            {
                _trackingInFlight = false;
                ApplyTrackingCopy();
            }
        }
    }

    private void MarkTrackingFailed()
    {
        _trackingSoftFailures++;
        if (PrintTracking is { } snapshot)
            PrintTracking = PrintTrackingText.MarkStale(snapshot);
    }

    private void ReplaceJobs(IReadOnlyList<JobDto> jobs, string? selectedId)
    {
        var previous = Jobs.ToDictionary(row => (row.Job.Kind, row.JobId));
        var next = jobs.Select(job => previous.TryGetValue((job.Kind, job.JobId), out var row) &&
            row.Job.Revision == job.Revision ? row : new JobRow(job)).ToList();
        _suppressJobSelection = true;
        try
        {
            if (!Jobs.SequenceEqual(next))
                Replace(Jobs, next);
            HasJobs = next.Count > 0;
            SelectedJob = next.FirstOrDefault(row => row.JobId == selectedId) ?? next.FirstOrDefault();
        }
        finally { _suppressJobSelection = false; }
        if (_trackedJobId is not null && SelectedJob?.JobId != _trackedJobId)
            CollapsePrintTracking();
        else
            ApplyTrackingCopy();
    }

    private void ApplyTrackingCopy()
    {
        foreach (var row in Jobs)
        {
            var open = row.JobId == _trackedJobId && row.CanTrack;
            row.SetTracking(open ? PrintTracking : null, open, _trackingSoftFailures > 0);
        }
    }

    private void MarkCurrentStatusStale(string deviceId)
    {
        if (DeviceStatus?.DeviceId == deviceId)
            DeviceStatus = MarkStale(DeviceStatus);
    }

    private void ApplyStatusCopy()
    {
        var listed = SelectedDevice?.Device;
        var live = DeviceStatus is { } snapshot && snapshot.DeviceId == listed?.DeviceId
            ? MergeLive(listed, snapshot)
            : listed;
        var mode = IsPrintTab ? "print" : IsScanTab ? "scan" : Tab;
        DeviceStatusSummary = live is null ? "" : DeviceStatusText.Summary(live, mode);
        var details = DeviceStatusText.Details(live, mode);
        DeviceNeedsAttention = DeviceStatusText.NeedsAttention(live, mode);
        DeviceIsOnline = !DeviceNeedsAttention && live?.Telemetry?.Live != false && live?.Status is "online" or "ready" or "idle" or "loaded";
        if (!DeviceStatusDetails.SequenceEqual(details))
            DeviceStatusDetails = details;
        HasDeviceStatusDetails = details.Count > 0;
    }

    private static DeviceDto MergeLive(DeviceDto listed, DeviceDto snapshot) => new()
    {
        DeviceId = listed.DeviceId,
        Name = listed.Name,
        Status = string.IsNullOrEmpty(snapshot.Status) ? listed.Status : snapshot.Status,
        Mock = listed.Mock,
        CanScan = listed.CanScan,
        CanPrint = listed.CanPrint,
        ConnectionType = listed.ConnectionType,
        Protocol = listed.Protocol,
        Manufacturer = listed.Manufacturer,
        Model = listed.Model,
        DriverName = listed.DriverName,
        DiscoveryOnly = listed.DiscoveryOnly,
        Telemetry = snapshot.Telemetry,
    };

    private static DeviceDto MarkStale(DeviceDto snapshot)
    {
        if (snapshot.Telemetry is not { } tel || !tel.Live)
            return snapshot;
        return new()
        {
            DeviceId = snapshot.DeviceId,
            Name = snapshot.Name,
            Status = snapshot.Status,
            Mock = snapshot.Mock,
            CanScan = snapshot.CanScan,
            CanPrint = snapshot.CanPrint,
            ConnectionType = snapshot.ConnectionType,
            Protocol = snapshot.Protocol,
            Manufacturer = snapshot.Manufacturer,
            Model = snapshot.Model,
            DriverName = snapshot.DriverName,
            DiscoveryOnly = snapshot.DiscoveryOnly,
            Telemetry = new DeviceTelemetryDto
            {
                ObservedAt = tel.ObservedAt,
                Source = tel.Source,
                Live = false,
                Reasons = tel.Reasons,
                QueueDepth = tel.QueueDepth,
                LocalQueueDepth = tel.LocalQueueDepth,
                FeederHasPaper = tel.FeederHasPaper,
                AcceptingJobs = tel.AcceptingJobs,
                Trays = tel.Trays,
                Supplies = tel.Supplies,
            },
        };
    }

    public async ValueTask DisposeAsync()
    {
        Interlocked.Increment(ref _statusGeneration);
        CollapsePrintTracking();
        _watch?.Dispose();
        _disposed = true;
        _cts.Cancel();
        ScanViewer.Dispose();
        PrintViewer.Dispose();
        await ResetPrintSessionAsync().ConfigureAwait(true);
        _cts.Dispose();
        await _client.DisposeAsync().ConfigureAwait(false);
    }
}
