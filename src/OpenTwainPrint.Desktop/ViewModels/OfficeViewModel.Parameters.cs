using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using OpenTwainPrint.Client;
using OpenTwainPrint.Desktop.Services;

namespace OpenTwainPrint.Desktop.ViewModels;

public sealed partial class OfficeViewModel
{
    [ObservableProperty] private decimal _scanWidth = 210;
    [ObservableProperty] private decimal _scanHeight = 297;
    [ObservableProperty] private int _pageLimit;
    [ObservableProperty] private int _brightness;
    [ObservableProperty] private int _contrast;
    [ObservableProperty] private bool _autoDeskew;
    [ObservableProperty] private bool _autoCrop;
    [ObservableProperty] private bool _skipBlankPages;
    [ObservableProperty] private decimal _printWidth = 210;
    [ObservableProperty] private decimal _printHeight = 297;
    [ObservableProperty] private decimal _offsetX;
    [ObservableProperty] private decimal _offsetY;
    [ObservableProperty] private ChoiceOption? _selectedEdge;
    public ObservableCollection<ChoiceOption> EdgeChoices { get; } = [];
    public bool ShowEdge => Duplex && EdgeChoices.Count > 0;
    public bool HasLimit => Capabilities?.ScanControls != null && PaperSource != "flatbed";
    public int LimitMaximum => Capabilities?.ScanControls?.PageLimit.Max ?? 1000;
    public bool HasEnhancements => Capabilities?.ScanControls?.Brightness != null;
    public bool ShowCustomScan => CustomRange != null;
    public string RangeHint => CustomRange is { } r
        ? $"宽 {r.MinWidthMm ?? 0}–{r.MaxWidthMm} mm · 高 {r.MinHeightMm ?? 0}–{r.MaxHeightMm} mm" : "";
    private CustomPaperSizeRange? CustomRange
    {
        get
        {
            if (SelectedScanSize?.Value is not { } key || !key.StartsWith("custom:") ||
                !int.TryParse(key.AsSpan(7), out var index)) return null;
            var paper = Capabilities?.ScanSources?.FirstOrDefault(s => s.PaperSource == PaperSource)?.PaperSizes
                ?? Capabilities?.ScanPaperSizes;
            return paper?.CustomRanges.ElementAtOrDefault(index);
        }
    }

    public bool ShowCustomPrint => PrintRange != null;
    private CustomPaperSizeRange? PrintRange => SelectedPrintSize?.Value is { } key && key.StartsWith("custom:") &&
        int.TryParse(key.AsSpan(7), out var index) ? Capabilities?.PrintPaperSizes?.CustomRanges.ElementAtOrDefault(index) : null;
    public string PrintRangeHint => PrintRange is { } r
        ? $"宽 {r.MinWidthMm ?? 0}–{r.MaxWidthMm} mm · 高 {r.MinHeightMm ?? 0}–{r.MaxHeightMm} mm" : "";
    partial void OnPrintWidthChanged(decimal value) { ResetCalibration(); QueuePrintPreview(); }
    partial void OnPrintHeightChanged(decimal value) { ResetCalibration(); QueuePrintPreview(); }

    private static bool Fits(decimal raw, double? min, double max, double? step)
    {
        var value = (double)raw;
        if (value <= 0 || value < (min ?? 0) || value > max) return false;
        if (step is not > 0) return true;
        var count = (value - (min ?? 0)) / step.Value;
        return Math.Abs(count - Math.Round(count)) < 1e-8;
    }

    private void RefreshScanParameters()
    {
        OnPropertyChanged(nameof(ShowCustomScan));
        OnPropertyChanged(nameof(RangeHint));
        OnPropertyChanged(nameof(HasLimit));
        OnPropertyChanged(nameof(LimitMaximum));
        OnPropertyChanged(nameof(HasEnhancements));
        if (Capabilities == null) return;
        ScanBlockReason = DeviceChoices.ScanBlockedReason(Capabilities, SelectedDevice?.IsMock == true, PaperSource);
        if (CustomRange is { } r && (!Fits(ScanWidth, r.MinWidthMm, r.MaxWidthMm, r.StepWidthMm) ||
            !Fits(ScanHeight, r.MinHeightMm, r.MaxHeightMm, r.StepHeightMm)))
            ScanBlockReason = $"请检查纸张尺寸。宽度步长 {r.StepWidthMm?.ToString() ?? "不限"}，高度步长 {r.StepHeightMm?.ToString() ?? "不限"}。";
        NotifySubmitState();
    }

    partial void OnScanWidthChanged(decimal value) => RefreshScanParameters();
    partial void OnScanHeightChanged(decimal value) => RefreshScanParameters();
    partial void OnOffsetXChanged(decimal value) { CalibrationMessage = ""; SyncBindables(); }
    partial void OnOffsetYChanged(decimal value) { CalibrationMessage = ""; SyncBindables(); }
    partial void OnSelectedEdgeChanged(ChoiceOption? value) { ResetCalibration(); SyncBindables(); }
    partial void OnPaperTrayChanged(string? value) => ResetCalibration();
}
