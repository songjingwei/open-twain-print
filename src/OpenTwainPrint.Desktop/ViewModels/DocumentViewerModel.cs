using System.Collections.ObjectModel;
using Avalonia;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace OpenTwainPrint.Desktop.ViewModels;

public sealed partial class DocumentViewerModel : ObservableObject, IDisposable
{
    private readonly Dictionary<int, int> _pageRotations = [];
    private double _pixelScale = 1;
    private bool _actualSize;

    public ObservableCollection<ThumbItem> Thumbs { get; } = [];
    public string RotationLabel { get; init; } = "旋转";
    public string RotationHint { get; init; } = "旋转当前页，保存时保留方向";

    public int RotationForPage(int index) => _pageRotations.GetValueOrDefault(index);

    [ObservableProperty] private Bitmap? _page;
    [ObservableProperty] private ThumbItem? _selectedThumb;
    [ObservableProperty] private int _pageIndex;
    [ObservableProperty] private int _pageCount;
    [ObservableProperty] private string _caption = "";
    [ObservableProperty] private double _zoom = 1;
    [ObservableProperty] private bool _fitWindow = true;
    [ObservableProperty] private Vector _pan = default;
    [ObservableProperty] private int _rotation;
    [ObservableProperty] private bool _hasPage;
    [ObservableProperty] private bool _canPrev;
    [ObservableProperty] private bool _canNext;
    [ObservableProperty] private bool _hasThumbs;
    [ObservableProperty] private string _zoomLabel = "适合窗口";
    [ObservableProperty] private Size _viewport = new(1, 1);

    public event Func<int, Task>? PageRequested;

    public double MinZoom => 0.25;
    public double MaxZoom => 8;

    public void Reset()
    {
        ClearThumbs();
        ReplacePage(null);
        PageIndex = 0;
        PageCount = 0;
        Caption = "";
        _pageRotations.Clear();
        Rotation = 0;
        Fit();
        UpdateFlags();
    }

    public void SetPageCount(int count, string? caption = null)
    {
        PageCount = Math.Max(0, count);
        if (caption is not null)
            Caption = caption;
        UpdateFlags();
    }

    public void ShowPage(int index, Bitmap? bitmap, string caption)
    {
        PageIndex = index;
        Caption = caption;
        ReplacePage(bitmap);
        if (index >= 0 && index < Thumbs.Count)
            SelectedThumb = Thumbs[index];
        Pan = default;
        Rotation = RotationForPage(index);
        if (FitWindow)
            Fit();
        else if (_actualSize)
            Actual();
        else
            RefreshZoomLabel();
        UpdateFlags();
    }

    public void SetViewport(Size size, double pixelScale = 1)
    {
        if (size.Width <= 0 || size.Height <= 0)
            return;
        Viewport = size;
        _pixelScale = pixelScale;
        if (FitWindow)
            Fit();
        else if (_actualSize)
            Actual();
        else
            RefreshZoomLabel();
    }

    public void ReplaceThumbs(IReadOnlyList<ThumbItem> items)
    {
        ClearThumbs();
        foreach (var item in items)
            Thumbs.Add(item);
        HasThumbs = Thumbs.Count > 0;
        SelectedThumb = PageIndex >= 0 && PageIndex < Thumbs.Count ? Thumbs[PageIndex] : Thumbs.FirstOrDefault();
    }

    [RelayCommand]
    private async Task PrevAsync()
    {
        if (!CanPrev)
            return;
        if (PageRequested is { } handler)
            await handler(PageIndex - 1).ConfigureAwait(true);
    }

    [RelayCommand]
    private async Task NextAsync()
    {
        if (!CanNext)
            return;
        if (PageRequested is { } handler)
            await handler(PageIndex + 1).ConfigureAwait(true);
    }

    [RelayCommand]
    private async Task SelectThumbAsync(ThumbItem? item)
    {
        if (item is null || item.Index == PageIndex || PageRequested is null)
            return;
        await PageRequested(item.Index).ConfigureAwait(true);
    }

    [RelayCommand]
    private void Fit()
    {
        FitWindow = true;
        _actualSize = false;
        Zoom = FitZoomFactor();
        Pan = default;
        ZoomLabel = "适合窗口";
    }

    [RelayCommand]
    private void Actual()
    {
        FitWindow = false;
        _actualSize = true;
        Zoom = ActualZoomFactor();
        Pan = default;
        ZoomLabel = "原始大小";
    }

    [RelayCommand]
    private void ZoomIn() => ApplyZoom(Zoom * 1.25);

    [RelayCommand]
    private void ZoomOut() => ApplyZoom(Zoom / 1.25);

    [RelayCommand]
    private void Rotate()
    {
        if (!HasPage)
            return;
        Rotation = (Rotation + 90) % 360;
        _pageRotations[PageIndex] = Rotation;
        if (FitWindow)
            Fit();
    }

    public void WheelZoom(double delta)
    {
        ApplyZoom(delta > 0 ? Zoom * 1.1 : Zoom / 1.1);
    }

    public void ToggleFitZoom()
    {
        if (FitWindow)
            ApplyZoom(Zoom * 1.75);
        else
            Fit();
    }

    public void NudgePan(double x, double y)
    {
        if (FitWindow || !HasPage)
            return;
        Pan = new Vector(Pan.X + x, Pan.Y + y);
    }

    private void ApplyZoom(double value)
    {
        if (!HasPage)
            return;
        FitWindow = false;
        _actualSize = false;
        var actual = ActualZoomFactor();
        Zoom = Math.Clamp(value, Math.Min(FitZoomFactor(), actual * MinZoom), actual * MaxZoom);
        RefreshZoomLabel();
    }

    private void RefreshZoomLabel()
    {
        var actual = ActualZoomFactor();
        ZoomLabel = Math.Abs(Zoom - actual) < 0.02 ? "原始大小" : $"{(Zoom / Math.Max(actual, 0.001)) * 100:0}%";
    }

    private double ActualZoomFactor()
    {
        if (Page is null || Viewport.Width <= 1 || Viewport.Height <= 1)
            return 1;
        var fit = Math.Min(Viewport.Width / Page.Size.Width, Viewport.Height / Page.Size.Height);
        return Page.PixelSize.Width / (Page.Size.Width * fit * _pixelScale);
    }

    private double FitZoomFactor()
    {
        if (Page is null || Rotation % 180 == 0)
            return 1;
        var size = Page.Size;
        var normal = Math.Min(Viewport.Width / size.Width, Viewport.Height / size.Height);
        var rotated = Math.Min(Viewport.Width / size.Height, Viewport.Height / size.Width);
        return rotated / normal;
    }

    private void UpdateFlags()
    {
        HasPage = Page is not null && PageCount > 0;
        HasThumbs = Thumbs.Count > 0;
        CanPrev = PageIndex > 0 && PageCount > 0;
        CanNext = PageIndex + 1 < PageCount;
        PrevCommand.NotifyCanExecuteChanged();
        NextCommand.NotifyCanExecuteChanged();
    }

    private void ReplacePage(Bitmap? bitmap)
    {
        var old = Page;
        Page = bitmap;
        if (!ReferenceEquals(old, bitmap))
            old?.Dispose();
        HasPage = Page is not null;
    }

    private void ClearThumbs()
    {
        foreach (var t in Thumbs)
            t.Dispose();
        Thumbs.Clear();
        SelectedThumb = null;
    }

    public void Dispose()
    {
        ClearThumbs();
        ReplacePage(null);
    }
}

public sealed class ThumbItem(int index, string label, Bitmap? image) : ObservableObject, IDisposable
{
    private Bitmap? _image = image;
    public int Index { get; } = index;
    public string Label { get; } = label;
    public Bitmap? Image => _image;

    public void SetImage(Bitmap? value)
    {
        var previous = _image;
        if (SetProperty(ref _image, value, nameof(Image)))
            previous?.Dispose();
    }

    public void Dispose() => SetImage(null);
}
