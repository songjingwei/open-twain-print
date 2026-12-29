using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using OpenTwainPrint.Client;
using OpenTwainPrint.Desktop.Services;
using OpenTwainPrint.Desktop.Services.Documents;

namespace OpenTwainPrint.Desktop.ViewModels;

public sealed partial class OfficeViewModel
{
    private readonly Func<Task<IReadOnlyList<string>>> _pickOverprintPdf;
    private readonly SemaphoreSlim _documentGate = new(1);
    private IDocumentSession? _printSession;
    private int _printRevision;
    private int _printLifetime;
    private PrintLayout? _renderedLayout;
    private IReadOnlyList<int> _renderedPages = [];
    private int _renderedSides;
    private bool _suspendPrintPreview;
    [ObservableProperty] private bool _printSettingsOpen;
    [ObservableProperty] private bool _printCalibrationOpen;

    public bool ShowPrintOptions => SelectedDevice is not null && CapabilitiesReady;
    public string PrintActionLabel => SelectedDevice switch
    {
        null => "选择打印机…",
        { IsMock: true } => IsOverprint ? "模拟套印" : $"模拟打印 · {Copies} 份",
        _ => IsOverprint ? "开始套印" : $"打印 · {Copies} 份",
    };
    public bool CanUsePrintAction => !Busy && HasPdf &&
        (SelectedDevice is null ? Devices.Count > 0 : IsOverprint ? CanStartOverprint : CanStartPrint);
    public string? PrintActionHint => !HasPdf || Busy ? null : SelectedDevice is null
        ? (Devices.Count > 0 ? "请选择这次要用的打印机。" : "没有可用打印机，请刷新设备。")
        : PrintBlockReason ?? PrintPreviewError ?? (OverprintDeviceUnsupported ? "这台打印机不支持套印所需的设置。" :
            PrintPreviewPending ? "正在准备预览…" : !CapabilitiesReady ? "打印机设置尚未就绪，请刷新设备。" :
            !UiText.CanSubmitPrint(SelectedDevice.Device) ? "这台打印机当前无法接收任务。" :
            IsOverprint && CalibrationBusy ? "正在处理偏移校准…" : CanUsePrintAction ? null : "请检查纸张和打印设置。");

    [RelayCommand]
    private void OpenPrintSettings() => PrintSettingsOpen = true;

    [RelayCommand]
    private void OpenPrintCalibration() => PrintCalibrationOpen = true;

    [RelayCommand]
    private void ClosePrintSettings() => PrintSettingsOpen = PrintCalibrationOpen = false;

    [ObservableProperty, NotifyPropertyChangedFor(nameof(SourcePageMaximum))] private int _sourcePageCount;
    public int SourcePageMaximum => Math.Max(1, SourcePageCount);
    [ObservableProperty] private int _currentSourcePage = 1;
    [ObservableProperty] private bool _showCurrentSourcePage;
    [ObservableProperty] private bool _printPreviewPending;
    [ObservableProperty] private string? _printPreviewError;

    [RelayCommand]
    private Task PickPdfAsync() => PickPrintFilesAsync(append: false);

    [RelayCommand]
    private Task AddPrintFilesAsync() => PickPrintFilesAsync(append: true);

    [RelayCommand]
    private Task ClearPrintFilesAsync() => ResetPrintSessionAsync();

    private async Task PickPrintFilesAsync(bool append)
    {
        if (!IsPrintTab || Busy || (OverprintMode && append))
            return;
        var lifetime = _printLifetime;
        try
        {
            var paths = OverprintMode ? await _pickOverprintPdf() : await _dialogs.PickPrintFilesAsync();
            if (lifetime == _printLifetime)
                await LoadPrintFilesAsync(paths, append);
        }
        catch (Exception ex) when (!_disposed && lifetime == _printLifetime) { Error = FormatError(ex); }
        catch (Exception) when (_disposed || lifetime != _printLifetime) { }
    }

    internal Task DropPrintFilesAsync(IReadOnlyList<string> paths) => LoadPrintFilesAsync(paths, append: HasPdf && !OverprintMode);

    private async Task LoadPrintFilesAsync(IReadOnlyList<string> paths, bool append)
    {
        if (paths.Count == 0 || !IsPrintTab || Busy || _disposed) return;
        var lifetime = _printLifetime;
        var overprint = OverprintMode;
        try
        {
            if (overprint && (paths.Count != 1 || !string.Equals(Path.GetExtension(paths[0]), ".pdf", StringComparison.OrdinalIgnoreCase)))
            {
                Error = "请选择一份批阅痕迹 PDF。";
                return;
            }
            SetPreviewPending();
            ++_printRevision;
            await _documentGate.WaitAsync();
            try
            {
                if (!IsPrintTab || lifetime != _printLifetime || _disposed)
                    return;
                _printSession ??= DocumentSessionFactory.Create();
                var session = _printSession;
                var files = await Task.Run(async () =>
                {
                    if (overprint)
                    {
                        await using var stream = File.OpenRead(paths[0]);
                        var header = new byte[5];
                        if (await stream.ReadAtLeastAsync(header, header.Length, false, _cts.Token) != header.Length ||
                            !header.AsSpan().SequenceEqual("%PDF-"u8))
                            throw new DocumentException("所选文件不是批阅痕迹 PDF，请重新选择。");
                    }
                    if (append && session.PageCount > 0)
                        await session.AddAsync(paths, _cts.Token);
                    else
                        await session.LoadAsync(paths, _cts.Token);
                    return session.Pages.ToArray();
                });
                if (!IsPrintTab || lifetime != _printLifetime || _disposed)
                    return;
                ResetCalibration();
                _suspendPrintPreview = true;
                try
                {
                    SourcePageCount = files.Length;
                    HasPdf = files.Length > 0;
                    if (!append)
                    {
                        PrintViewer.Reset();
                        CurrentSourcePage = 1;
                    }
                    var count = files.Select(p => p.Path).Distinct().Count();
                    PdfName = count <= 1 ? files.FirstOrDefault()?.FileName ?? "未选择文件" : $"{files[0].FileName} 等 {count} 个文件";
                    Error = null;
                }
                finally { _suspendPrintPreview = false; }
            }
            finally { _documentGate.Release(); }
            await RefreshPrintPreviewAsync();
        }
        catch (Exception ex) when (!_disposed)
        {
            if (!IsPrintTab || lifetime != _printLifetime)
                return;
            if (!append)
                await ResetPrintSessionAsync();
            else
                await RefreshPrintPreviewAsync();
            Error = FormatError(ex);
        }
        catch (OperationCanceledException) when (_disposed) { }
    }

    private async Task ResetPrintSessionAsync()
    {
        ++_printRevision;
        ++_printLifetime;
        _renderedLayout = null;
        _renderedPages = [];
        SourcePageCount = 0;
        HasPdf = false;
        PdfName = "未选择文件";
        PrintPreviewError = null;
        PrintPreviewPending = false;
        PrintViewer.Reset();
        SyncBindables();
        await _documentGate.WaitAsync();
        try
        {
            var session = _printSession;
            _printSession = null;
            if (session is not null)
                await session.DisposeAsync();
        }
        finally { _documentGate.Release(); }
    }

    private void SetPreviewPending()
    {
        _renderedLayout = null;
        PrintPreviewError = null;
        PrintPreviewPending = true;
        SyncBindables();
    }

    private void QueuePrintPreview(bool force = false)
    {
        if (IsPrintTab && HasPdf && !_disposed && (force || (!_suspendPrintPreview && !_applyingChoices)))
            _ = RefreshPrintPreviewAsync(delay: !force);
    }

    private PrintLayout CurrentPrintLayout()
    {
        var paper = DeviceChoices.TryParseMediaKey(SelectedPrintSize?.Value, out var w, out var h)
            ? new PaperMm(w, h) : PaperMm.A4;
        if (PrintRange is { } range)
        {
            if (PrintWidth > PrintHeight || !Fits(PrintWidth, range.MinWidthMm, range.MaxWidthMm, range.StepWidthMm) ||
                !Fits(PrintHeight, range.MinHeightMm, range.MaxHeightMm, range.StepHeightMm))
                throw new DocumentException("请按所选范围填写竖向纸张尺寸，宽度不能大于高度。");
            paper = new PaperMm((double)PrintWidth, (double)PrintHeight);
        }
        if (OverprintMode)
            return new PrintLayout { Paper = paper, Fit = PrintFitMode.ActualSize };

        var custom = SelectedPageRange?.Value == "custom";
        if (custom && string.IsNullOrWhiteSpace(CustomPageRange))
            throw new DocumentException("请输入页码，例如 1,3-5。");
        return new PrintLayout
        {
            Paper = paper,
            Orientation = SelectedOrientation?.Value == "landscape" ? PageOrientation.Landscape : PageOrientation.Portrait,
            Fit = SelectedScaling?.Value == "none" ? PrintFitMode.ActualSize : PrintFitMode.Fit,
            NUp = int.TryParse(SelectedNUp?.Value, out var nup) ? (NUp)nup : NUp.One,
            PageRange = custom ? CustomPageRange : null,
            CurrentPage = ShowCurrentSourcePage ? CurrentSourcePage : null,
        };
    }

    private async Task RefreshPrintPreviewAsync(bool delay = false)
    {
        var revision = ++_printRevision;
        SetPreviewPending();
        try
        {
            var layout = CurrentPrintLayout();
            if (delay)
                await Task.Delay(120);
            if (revision != _printRevision || _disposed)
                return;
            await RenderPrintPreviewAsync(revision, layout);
        }
        catch (Exception ex) when (revision == _printRevision && !_disposed)
        {
            PrintViewer.Reset();
            PrintPreviewError = FormatError(ex);
        }
        catch (Exception) when (revision != _printRevision || _disposed) { }
        finally
        {
            if (revision == _printRevision && !_disposed)
            {
                PrintPreviewPending = false;
                SyncBindables();
            }
        }
    }

    private async Task RenderPrintPreviewAsync(int revision, PrintLayout layout)
    {
        var index = PrintViewer.PageIndex;
        var overprint = OverprintMode;
        await _documentGate.WaitAsync();
        try
        {
            if (revision != _printRevision || _printSession is not { } session)
                return;
            var frame = await Task.Run(async () =>
            {
                if (overprint && session.Pages.Any(page =>
                        Math.Abs(page.WidthPt - ContentFit.MmToPt(layout.Paper.WidthMm)) > ContentFit.MmToPt(0.5) ||
                        Math.Abs(page.HeightPt - ContentFit.MmToPt(layout.Paper.HeightMm)) > ContentFit.MmToPt(0.5)))
                    throw new DocumentException("批阅痕迹 PDF 的每一页都必须与所选纸型同尺寸。请核对纸型后再套印。");
                var pages = session.ResolveRange(layout.PageRange, layout.CurrentPage);
                var count = session.SheetCount(layout);
                var sheet = Math.Clamp(index, 0, count - 1);
                var bytes = await session.RenderSheetAsync(sheet, layout, cancellationToken: _cts.Token);
                return (pages, count, sheet, bytes);
            });
            if (revision != _printRevision || _disposed)
                return;
            _renderedPages = frame.pages;
            _renderedSides = frame.count;
            _renderedLayout = layout;
            PrintViewer.SetPageCount(frame.count);
            PrintViewer.ShowPage(frame.sheet, ToBitmap(frame.bytes), $"第 {frame.sheet + 1} / {frame.count} 面");
            PrintViewer.ReplaceThumbs(Enumerable.Range(0, frame.count)
                .Select(i => new ThumbItem(i, $"第 {i + 1} 面", null)).ToArray());
            _ = LoadPrintThumbnailsAsync(revision, layout, frame.count);
        }
        finally { _documentGate.Release(); }
    }

    private async Task LoadPrintThumbnailsAsync(int revision, PrintLayout layout, int count)
    {
        var raster = new RasterOptions { MaxEdgePx = DocumentLimits.ThumbnailMaxEdgePx };
        for (var i = 0; i < count && revision == _printRevision && !_disposed; i++)
        {
            await _documentGate.WaitAsync();
            try
            {
                if (revision != _printRevision || _disposed || _printSession is not { } session)
                    return;
                var bytes = await session.RenderSheetAsync(i, layout, raster, _cts.Token);
                if (revision == _printRevision && !_disposed)
                    PrintViewer.Thumbs[i].SetImage(ToBitmap(bytes));
            }
            catch (Exception) when (revision != _printRevision || _disposed) { return; }
            catch (Exception) { /* A failed thumbnail does not invalidate the full-size preview. */ }
            finally { _documentGate.Release(); }
        }
    }

    private async Task LoadPrintSheetAsync(int index)
    {
        if (PrintPreviewPending || _renderedLayout is not { } layout || index < 0 || index >= _renderedSides)
            return;
        var revision = _printRevision;
        await _documentGate.WaitAsync();
        try
        {
            if (revision != _printRevision || _printSession is not { } session || _disposed)
                return;
            var bytes = await Task.Run(() => session.RenderSheetAsync(index, layout, cancellationToken: _cts.Token));
            if (revision != _printRevision || _disposed)
                return;
            PrintViewer.ShowPage(index, ToBitmap(bytes), $"第 {index + 1} / {_renderedSides} 面");
            if (!ShowCurrentSourcePage)
                CurrentSourcePage = _renderedPages[index * (int)layout.NUp] + 1;
        }
        catch (Exception ex) when (!_disposed) { PrintPreviewError = FormatError(ex); NotifySubmitState(); }
        catch (OperationCanceledException) when (_disposed) { }
        finally { _documentGate.Release(); }
    }

    private string BuildPrintSummary()
    {
        if (!HasPdf)
            return "";
        var device = SelectedDevice?.DisplayName ?? "未选打印机";
        if (SelectedDevice?.IsMock == true)
            device += "（模拟，不会出纸）";
        var paper = ShowCustomPrint ? $"{PrintWidth} × {PrintHeight} mm" : SelectedPrintSize?.Label ?? "A4 预览";
        var duplex = !OverprintMode && Duplex;
        var copies = OverprintMode ? 1 : Copies;
        var sides = duplex ? $"双面 {SelectedEdge?.Label}" : "单面";
        var ink = Color ? "彩色" : "黑白";
        var counts = _renderedLayout is null ? "" :
            $" · 选中 {_renderedPages.Count}/{SourcePageCount} 页 · 共 {((duplex ? (_renderedSides + 1) / 2 : _renderedSides) * (long)copies)} 张";
        var orientation = OverprintMode ? "纵向" : SelectedOrientation?.Label ?? "纵向";
        var fit = OverprintMode ? "原始大小" : SelectedScaling?.Label ?? "适合纸张";
        var nup = OverprintMode ? "每张 1 页" : SelectedNUp?.Label;
        var tray = SelectedTray?.Label ?? "自动";
        if (PaperTray?.StartsWith("ipp:", StringComparison.Ordinal) == true)
            tray += " · IPP 直印（绕过 Windows 队列，局域网传输可能未加密）";
        var offset = OverprintMode ? $"\n套印偏移 X {OffsetX} / Y {OffsetY} mm" : "";
        return $"{device} · {paper} · {copies} 份 · {sides} · {ink}{counts}\n{orientation} · {fit} · {nup} · {tray}{offset}";
    }

    private string BuildMorePrintSummary()
    {
        var pages = SelectedPageRange?.Value switch
        {
            "current" => $"当前页 {CurrentSourcePage}",
            "custom" => string.IsNullOrWhiteSpace(CustomPageRange) ? "自定义页码" : $"页码 {CustomPageRange}",
            _ => "全部页",
        };
        return $"{SelectedOrientation?.Label ?? "纵向"} · {SelectedNUp?.Label ?? "每张 1 页"} · {pages}";
    }

    [RelayCommand(CanExecute = nameof(CanStartPrint))]
    private Task StartPrintAsync() => SubmitPrintAsync(overprint: false);

    private async Task SubmitPrintAsync(bool overprint)
    {
        bool CanSubmit() => overprint ? CanStartOverprint : CanStartPrint;
        if (!CanSubmit() || _renderedLayout is not { } layout || SelectedDevice is not { } device)
            return;
        var revision = _printRevision;
        var capabilities = _capabilitiesGeneration;
        var copies = overprint ? 1 : Copies;
        var duplex = !overprint && Duplex;
        var edge = duplex ? SelectedEdge?.Value : null;
        var x = overprint ? OffsetX : 0m;
        var y = overprint ? OffsetY : 0m;
        var color = Color;
        var tray = PaperTray;
        var name = PdfName;
        var summary = PrintSummary;
        bool Matches() => CanSubmit() && revision == _printRevision && capabilities == _capabilitiesGeneration &&
            color == Color && tray == PaperTray && (overprint ? x == OffsetX && y == OffsetY :
                copies == Copies && duplex == Duplex && (!duplex || edge == SelectedEdge?.Value));

        try
        {
            ComposeResult composed;
            await _documentGate.WaitAsync();
            try
            {
                if (!Matches() || _printSession is not { } session)
                    return;
                composed = await Task.Run(() => session.ComposePrintPdfAsync(layout, _cts.Token));
            }
            finally { _documentGate.Release(); }
            if (!Matches())
                return;
            if (overprint && !composed.Passthrough)
                throw new DocumentException("批阅痕迹 PDF 的每一页都必须与所选纸型同尺寸，才能按原尺寸套印。");
            if (composed.Pdf.Length > DocumentLimits.MaxFileBytes || composed.PageCount > DocumentLimits.MaxOutputPages)
                throw new DocumentException("打印文件超过 10 MB 或 50 页，请减少选中的页数。");

            var mode = device.IsMock ? "模拟打印，不会出纸" : "真机打印会实际出纸";
            var title = overprint ? (device.IsMock ? "模拟套印" : "确认开始套印") : (device.IsMock ? "模拟打印" : "确认真机打印");
            var confirmed = await _dialogs.ConfirmAsync(title,
                overprint
                    ? $"{mode}。将按原尺寸单面、每张一页套印批阅痕迹。\n{name}\n{summary}\n请核对 PDF 与原卷页序一致，并确认原卷已按正确方向放好。"
                    : $"{mode}。\n{name}\n{summary}\n是否提交？");
            if (!confirmed || !Matches())
                return;

            var options = new PrintOptions
            {
                DeviceId = device.DeviceId,
                PaperTray = tray,
                MediaSize = new PrintMediaSize { WidthMm = composed.PhysicalPaper.WidthMm, HeightMm = composed.PhysicalPaper.HeightMm },
                Scaling = "none",
                OffsetMm = overprint ? new PrintOffsetMm { X = (double)x, Y = (double)y } : null,
                DuplexEdge = duplex ? edge : null,
                Copies = copies,
                Duplex = duplex,
                Color = color,
            };
            JobDto? submitted = null;
            var submitting = device.IsMock ? "正在提交模拟打印…" : "正在提交打印…";
            await RunAsync(submitting, async ct =>
            {
                await using var stream = new MemoryStream(composed.Pdf, writable: false);
                submitted = await _client.PrintAsync(stream, options, fileName: "print.pdf", cancellationToken: ct);
            });
            if (submitted is not null)
            {
                TrackPrintJob(Jobs.FirstOrDefault(j => j.JobId == submitted.JobId) ?? new JobRow(submitted));
                if (IsPrintTab && (string.IsNullOrEmpty(Progress) || Progress == submitting))
                    Progress = overprint
                        ? (device.IsMock ? "模拟套印已受理" : "套印已提交，请核对原卷")
                        : (device.IsMock ? "模拟打印已受理" : "打印已提交，请核对出纸");
            }
        }
        catch (Exception ex) when (!_disposed) { Error = FormatError(ex); }
        catch (OperationCanceledException) when (_disposed) { }
    }

    partial void OnDuplexChanged(bool value)
    {
        ResetCalibration();
        OnPropertyChanged(nameof(ShowEdge));
        SyncBindables();
    }
    partial void OnColorChanged(bool value) => SyncBindables();
    partial void OnCustomPageRangeChanged(string value) { if (ShowCustomRange) QueuePrintPreview(); }
    partial void OnCurrentSourcePageChanged(int value) { if (ShowCurrentSourcePage) QueuePrintPreview(); }
    partial void OnSelectedPageRangeChanged(ChoiceOption? value)
    {
        ShowCurrentSourcePage = value?.Value == "current";
        ShowCustomRange = value?.Value == "custom";
        QueuePrintPreview();
    }
    partial void OnSelectedOrientationChanged(ChoiceOption? value) { ResetCalibration(); QueuePrintPreview(); }
    partial void OnSelectedNUpChanged(ChoiceOption? value) { ResetCalibration(); QueuePrintPreview(); }
    partial void OnSelectedScalingChanged(ChoiceOption? value) { ResetCalibration(); QueuePrintPreview(); }

    private sealed record PrintModeSnapshot(
        int Copies, bool Duplex, bool Color, string? Edge, string? Scaling, string? NUp,
        string? Orientation, string? PageRange, string CustomRange, int SourcePage,
        string? DeviceId, string? Paper, string? Tray, decimal Width, decimal Height);
    private PrintModeSnapshot? _plainPrintSnapshot;

    [RelayCommand]
    private async Task EnterOverprintAsync()
    {
        if (!IsPlainPrint || Busy || _disposed) return;
        var lifetime = _printLifetime;
        if (HasPdf && !await _dialogs.ConfirmAsync("切换到原卷套印",
            "进入套印会清空普通打印文件。请重新选择与原卷同尺寸、同页序的批阅痕迹 PDF。"))
            return;
        if (!IsPlainPrint || Busy || _disposed || lifetime != _printLifetime) return;
        _plainPrintSnapshot = new PrintModeSnapshot(Copies, Duplex, Color, SelectedEdge?.Value, SelectedScaling?.Value,
            SelectedNUp?.Value, SelectedOrientation?.Value, SelectedPageRange?.Value, CustomPageRange, CurrentSourcePage,
            SelectedDevice?.DeviceId, SelectedPrintSize?.Value, SelectedTray?.Value, PrintWidth, PrintHeight);
        var reset = ResetPrintSessionAsync();
        MorePrintExpanded = false;
        CalibrationExpanded = false;
        Copies = 1;
        Duplex = false;
        SelectedNUp = NUpChoices[0];
        SelectedOrientation = OrientationChoices[0];
        SelectedScaling = ScalingChoices.First(s => s.Value == "none");
        SelectedPageRange = PageRangeChoices[0];
        ResetCalibration();
        OverprintMode = true;
        QueuePrintPreview(force: true);
        await reset;
    }

    [RelayCommand]
    private Task ExitOverprintAsync()
    {
        if (!IsOverprint || Busy) return Task.CompletedTask;
        var reset = ResetPrintSessionAsync();
        RestorePlainPrintSettings();
        QueuePrintPreview(force: true);
        return reset;
    }

    private void RestorePlainPrintSettings()
    {
        if (!OverprintMode) return;
        var snapshot = _plainPrintSnapshot;
        _plainPrintSnapshot = null;
        CalibrationExpanded = false;
        ResetCalibration();
        OverprintMode = false;
        if (snapshot is not null)
        {
            Copies = snapshot.Copies;
            Duplex = Capabilities?.PrintOptions?.Duplex.Contains(snapshot.Duplex) == true ? snapshot.Duplex : Duplex;
            Color = Capabilities?.PrintOptions?.Color.Contains(snapshot.Color) == true ? snapshot.Color : Color;
            if (SelectedDevice?.DeviceId == snapshot.DeviceId)
            {
                SelectedPrintSize = PrintSizeChoices.FirstOrDefault(s => s.Value == snapshot.Paper) ?? SelectedPrintSize;
                SelectedTray = TrayChoices.FirstOrDefault(s => s.Value == snapshot.Tray) ?? SelectedTray;
                PrintWidth = snapshot.Width;
                PrintHeight = snapshot.Height;
            }
            SelectedEdge = snapshot.Edge is null ? SelectedEdge : EdgeChoices.FirstOrDefault(e => e.Value == snapshot.Edge) ?? SelectedEdge;
            SelectedScaling = ScalingChoices.FirstOrDefault(s => s.Value == snapshot.Scaling) ?? SelectedScaling;
            SelectedNUp = NUpChoices.FirstOrDefault(s => s.Value == snapshot.NUp) ?? SelectedNUp;
            SelectedOrientation = OrientationChoices.FirstOrDefault(s => s.Value == snapshot.Orientation) ?? SelectedOrientation;
            SelectedPageRange = PageRangeChoices.FirstOrDefault(s => s.Value == snapshot.PageRange) ?? SelectedPageRange;
            CustomPageRange = snapshot.CustomRange;
            CurrentSourcePage = snapshot.SourcePage;
        }
        SyncBindables();
    }

    private bool SupportsOverprint => Capabilities?.PrintOptions is { } options &&
        options.Copies.Min <= 1 && options.Copies.Max >= 1 && options.Duplex.Contains(false) && options.ScalingModes.Contains("none");
    public bool OverprintDeviceUnsupported => IsOverprint && CapabilitiesReady && !SupportsOverprint;
    public bool CanCalibrateOverprint => IsOverprint && HasPdf && !Busy && CapabilitiesReady && SupportsOverprint;
    public bool CanStartOverprint => CanCalibrateOverprint && CanSubmitPrintDocument && !CalibrationBusy;

    [RelayCommand(CanExecute = nameof(CanStartOverprint))]
    private Task StartOverprintAsync() => SubmitPrintAsync(overprint: true);

    partial void OnCalibrationBusyChanged(bool value) => NotifySubmitState();

    partial void OnOverprintModeChanged(bool value)
    {
        ClosePrintSettings();
        OnPropertyChanged(nameof(IsOverprint));
        OnPropertyChanged(nameof(IsPlainPrint));
        RefreshPresetChoices();
        SyncBindables();
    }
    partial void OnSelectedPrintSizeChanged(ChoiceOption? value)
    {
        ResetCalibration();
        OnPropertyChanged(nameof(ShowCustomPrint));
        OnPropertyChanged(nameof(PrintRangeHint));
        if (!_applyingChoices && IsPrintTab && SelectedDevice is { } device && value is not null && PrintSizeChoices.Contains(value))
            _printSizes[device.DeviceId] = value.Value;
        QueuePrintPreview();
        NotifySubmitState();
    }

    private static Bitmap ToBitmap(byte[] bytes)
    {
        using var stream = new MemoryStream(bytes, writable: false);
        return new Bitmap(stream);
    }
}
