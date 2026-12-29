using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using OpenTwainPrint.Client;
using OpenTwainPrint.Desktop.Services;
using OpenTwainPrint.Desktop.Services.Documents;

namespace OpenTwainPrint.Desktop.ViewModels;

public sealed partial class OfficeViewModel
{
    private readonly SemaphoreSlim _documentGate = new(1);
    private IDocumentSession? _printSession;
    private int _printRevision;
    private int _printLifetime;
    private PrintLayout? _renderedLayout;
    private IReadOnlyList<int> _renderedPages = [];
    private int _renderedSides;
    private bool _suspendPrintPreview;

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
        if (!IsPrintTab || Busy)
            return;
        var lifetime = _printLifetime;
        try
        {
            var paths = await _dialogs.PickPrintFilesAsync();
            if (paths.Count == 0 || !IsPrintTab || lifetime != _printLifetime || _disposed)
                return;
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

    private void QueuePrintPreview()
    {
        if (IsPrintTab && HasPdf && !_suspendPrintPreview && !_applyingChoices && !_disposed)
            _ = RefreshPrintPreviewAsync(delay: true);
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
        await _documentGate.WaitAsync();
        try
        {
            if (revision != _printRevision || _printSession is not { } session)
                return;
            var frame = await Task.Run(async () =>
            {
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
        var sides = Duplex ? $"双面 {SelectedEdge?.Label}" : "单面";
        var ink = Color ? "彩色" : "黑白";
        var counts = _renderedLayout is null ? "" :
            $" · 选中 {_renderedPages.Count}/{SourcePageCount} 页 · 共 {((Duplex ? (_renderedSides + 1) / 2 : _renderedSides) * (long)Copies)} 张";
        var orientation = SelectedOrientation?.Label ?? "纵向";
        var fit = SelectedScaling?.Label ?? "适合纸张";
        var tray = SelectedTray?.Label ?? "自动";
        if (PaperTray?.StartsWith("ipp:", StringComparison.Ordinal) == true)
            tray += " · IPP 直印（绕过 Windows 队列，局域网传输可能未加密）";
        return $"{device} · {paper} · {Copies} 份 · {sides} · {ink}{counts}\n{orientation} · {fit} · {SelectedNUp?.Label} · {tray}\n套印偏移 X {OffsetX} / Y {OffsetY} mm";
    }

    private string BuildMorePrintSummary()
    {
        var pages = SelectedPageRange?.Value switch
        {
            "current" => $"当前页 {CurrentSourcePage}",
            "custom" => string.IsNullOrWhiteSpace(CustomPageRange) ? "自定义页码" : $"页码 {CustomPageRange}",
            _ => "全部页",
        };
        return $"{pages} · {SelectedOrientation?.Label ?? "纵向"} · {SelectedNUp?.Label ?? "每张 1 页"}";
    }

    [RelayCommand(CanExecute = nameof(CanStartPrint))]
    private async Task StartPrintAsync()
    {
        if (!CanStartPrint || _renderedLayout is not { } layout || SelectedDevice is not { } device)
            return;
        var revision = _printRevision;
        var capabilities = _capabilitiesGeneration;
        var copies = Copies;
        var duplex = Duplex;
        var edge = SelectedEdge?.Value;
        var x = OffsetX;
        var y = OffsetY;
        var color = Color;
        var tray = PaperTray;
        var name = PdfName;
        var summary = PrintSummary;
        var matches = () => CanStartPrint && revision == _printRevision && capabilities == _capabilitiesGeneration &&
            edge == SelectedEdge?.Value && x == OffsetX && y == OffsetY &&
            copies == Copies && duplex == Duplex && color == Color && tray == PaperTray;

        try
        {
            ComposeResult composed;
            await _documentGate.WaitAsync();
            try
            {
                if (!matches() || _printSession is not { } session)
                    return;
                composed = await Task.Run(() => session.ComposePrintPdfAsync(layout, _cts.Token));
            }
            finally { _documentGate.Release(); }
            if (!matches())
                return;
            if (composed.Pdf.Length > DocumentLimits.MaxFileBytes || composed.PageCount > DocumentLimits.MaxOutputPages)
                throw new DocumentException("打印文件超过 10 MB 或 50 页，请减少选中的页数。");

            var mode = device.IsMock ? "模拟打印，不会出纸" : "真机打印会实际出纸";
            var confirmed = await _dialogs.ConfirmAsync(device.IsMock ? "模拟打印" : "确认真机打印",
                $"{mode}。\n{name}\n{summary}\n是否提交？");
            if (!confirmed || !matches())
                return;

            var options = new PrintOptions
            {
                DeviceId = device.DeviceId,
                PaperTray = tray,
                MediaSize = new PrintMediaSize { WidthMm = composed.PhysicalPaper.WidthMm, HeightMm = composed.PhysicalPaper.HeightMm },
                Scaling = "none",
                OffsetMm = new PrintOffsetMm { X = (double)x, Y = (double)y },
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
                    Progress = device.IsMock ? "模拟打印已受理" : "打印已提交，请核对出纸";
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
