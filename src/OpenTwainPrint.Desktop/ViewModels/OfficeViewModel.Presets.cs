using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using OpenTwainPrint.Client;
using OpenTwainPrint.Desktop.Services;

namespace OpenTwainPrint.Desktop.ViewModels;

public sealed partial class OfficeViewModel
{
    [ObservableProperty] private string _calibrationMessage = "";
    [ObservableProperty] private bool _calibrationBusy;

    private static int RangeIndex(CustomPaperSizeRange[]? ranges, PresetDto p) =>
        Array.FindIndex(ranges ?? [], r => p.WidthMm is > 0 and <= 100000 && p.HeightMm is > 0 and <= 100000 &&
            Fits((decimal)p.WidthMm, r.MinWidthMm, r.MaxWidthMm, r.StepWidthMm) &&
            Fits((decimal)p.HeightMm, r.MinHeightMm, r.MaxHeightMm, r.StepHeightMm));

    private bool ApplyScanPreset(PresetDto p)
    {
        if (Capabilities is not { } caps || p.PaperSource is not { } source) return false;
        var choices = DeviceChoices.ForScan(caps, IsMockDevice, source);
        var ranges = caps.ScanSources?.FirstOrDefault(s => s.PaperSource == source)?.PaperSizes?.CustomRanges
            ?? (caps.ScanSources is { Length: > 1 } ? [] : caps.ScanPaperSizes?.CustomRanges);
        var size = p.PageSize ?? $"custom:{RangeIndex(ranges, p)}";
        var controls = caps.ScanControls;
        if (choices.PaperSource != source || !choices.Dpi.Contains(p.Dpi ?? 0) || !choices.ColorModes.Contains(p.ColorMode) ||
            !choices.PageSizes.Any(s => s.Name == size) || (p.PageLimit ?? 0) > (controls?.PageLimit.Max ?? 0) ||
            (p.AutoDeskew == true && controls?.AutoDeskew != true) || (p.AutoCrop == true && controls?.AutoCrop != true) ||
            (p.SkipBlankPages == true && controls?.SkipBlankPages != true) ||
            (p.Brightness is not (null or 0) && controls?.Brightness == null) ||
            (p.Contrast is not (null or 0) && controls?.Contrast == null)) return false;
        SelectedSource = SourceChoices.Single(s => s.Value == source);
        if (p.PageSize == null) { ScanWidth = (decimal)p.WidthMm!.Value; ScanHeight = (decimal)p.HeightMm!.Value; }
        SelectedScanSize = ScanSizeChoices.Single(s => s.Value == size);
        SelectedDpi = DpiChoices.Single(s => s.Value == p.Dpi.ToString());
        SelectedColor = ColorChoices.Single(s => s.Value == p.ColorMode);
        JpegQuality = p.JpegQuality!.Value;
        PageLimit = p.PageLimit ?? 0;
        Brightness = p.Brightness ?? 0;
        Contrast = p.Contrast ?? 0;
        AutoCrop = p.AutoCrop == true;
        AutoDeskew = p.AutoDeskew == true;
        SkipBlankPages = p.SkipBlankPages == true;
        return true;
    }

    private bool ApplyPrintPreset(PresetDto p)
    {
        if (Capabilities?.PrintOptions is not { } caps || p.Copies is not int copies || copies < CopiesMin || copies > CopiesMax ||
            !caps.Color.Contains(p.Color!.Value) || !caps.Duplex.Contains(p.Duplex!.Value) ||
            !caps.ScalingModes.Contains(p.Scaling) || (p.DuplexEdge != null && !EdgeChoices.Any(e => e.Value == p.DuplexEdge))) return false;
        var tray = p.PaperTray == null ? SelectedTray : TrayChoices.FirstOrDefault(s => s.Value == p.PaperTray);
        var size = SelectedPrintSize;
        if (p.WidthMm is double width && p.HeightMm is double height)
        {
            var key = DeviceChoices.MediaKey(width, height);
            size = PrintSizeChoices.FirstOrDefault(s => s.Value == key) ?? PrintSizeChoices.FirstOrDefault(s =>
                s.Value == $"custom:{RangeIndex(Capabilities.PrintPaperSizes?.CustomRanges, p)}");
        }
        if (size == null || tray == null) return false;
        if (size.Value.StartsWith("custom:") && p.WidthMm != null)
        { PrintWidth = (decimal)p.WidthMm.Value; PrintHeight = (decimal)p.HeightMm!.Value; }
        SelectedTray = tray;
        SelectedPrintSize = size;
        Copies = copies;
        Color = p.Color.Value;
        Duplex = p.Duplex.Value;
        if (Duplex) SelectedEdge = EdgeChoices.Single(e => e.Value == p.DuplexEdge);
        SelectedScaling = ScalingChoices.Single(s => s.Value == p.Scaling);
        SelectedNUp = NUpChoices[0];
        SelectedOrientation = OrientationChoices[0];
        ResetCalibration();
        CalibrationMessage = "请核对纸盒和纸张，按需读取校准值。";
        return true;
    }

    private long _pathRevision;
    [RelayCommand]
    private void ResetCalibration()
    {
        _pathRevision++;
        OffsetX = OffsetY = 0;
        CalibrationMessage = "";
    }

    [RelayCommand]
    private async Task CalibrationAsync(string action)
    {
        if (!CapabilitiesReady || !IsPrintTab || SelectedDevice is not { } device ||
            _client is not ICalibrationClient client || CalibrationBusy) return;
        if (SelectedScaling?.Value != "none" || SelectedNUp?.Value != "1" || SelectedOrientation?.Value != "portrait")
        {
            CalibrationMessage = "请先选择原始大小、纵向和每张 1 页。";
            return;
        }
        var revision = _pathRevision;
        var generation = _capabilitiesGeneration;
        var x = OffsetX;
        var y = OffsetY;
        bool Current() => !_disposed && revision == _pathRevision && generation == _capabilitiesGeneration &&
            x == OffsetX && y == OffsetY && IsPrintTab;
        CalibrationBusy = true;
        try
        {
            var paper = CurrentPrintLayout().Paper;
            var options = new PrintOptions
            {
                DeviceId = device.DeviceId, PaperTray = PaperTray, Scaling = "none", Copies = 1,
                MediaSize = new() { WidthMm = paper.WidthMm, HeightMm = paper.HeightMm },
                Duplex = Duplex, DuplexEdge = Duplex ? SelectedEdge?.Value : null, Color = Color,
                OffsetMm = new() { X = (double)x, Y = (double)y }
            };
            if (action != "read")
            {
                var operation = action == "save" ? $"保存并覆盖偏移 X {x} / Y {y} mm" : "删除已保存的偏移";
                var path = $"{device.DisplayName} · {UiText.Tray(PaperTray)} · {paper.WidthMm} × {paper.HeightMm} mm · {(Duplex ? SelectedEdge?.Label ?? "双面" : "单面")}";
                if (!await _dialogs.ConfirmAsync("套印校准", $"{path}\n确认{operation}？") || !Current()) return;
            }
            var result = await client.CalibrationAsync(action, options, _cts.Token);
            if (!Current()) return;
            if (action == "delete") ResetCalibration();
            if (action == "read" && result.Found)
            {
                OffsetX = (decimal)result.X;
                OffsetY = (decimal)result.Y;
            }
            CalibrationMessage = action switch
            {
                "delete" => "已删除，当前偏移已归零。",
                "save" => "已保存到本机，可在此纸路下读取。",
                _ => result.Found ? "已应用保存的偏移，请试印核对。" : "此纸路还没有保存的偏移。"
            };
        }
        catch (Exception ex) { if (Current()) CalibrationMessage = FormatError(ex); }
        finally { CalibrationBusy = false; }
    }
}
