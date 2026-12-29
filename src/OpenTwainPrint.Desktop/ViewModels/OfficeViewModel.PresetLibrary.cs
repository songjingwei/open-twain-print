using System.Collections.ObjectModel;
using System.Text.Json;
using System.Text.Json.Serialization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using OpenTwainPrint.Client;
using OpenTwainPrint.Desktop.Services;

namespace OpenTwainPrint.Desktop.ViewModels;

public sealed partial class OfficeViewModel
{
    private PresetSnapshotDto? _library;
    private long _libraryGeneration;
    public ObservableCollection<ChoiceOption> PresetChoices { get; } = [];
    [ObservableProperty] private ChoiceOption? _selectedPreset;
    [ObservableProperty] private string _presetName = "";
    [ObservableProperty] private string _presetMessage = "";
    private const string BuiltInOverprintPresetId = "overprint";
    private const string DailyPrintPresetId = "@daily-print";
    private string PresetKind => IsScanTab ? "scan" : "print";
    private bool IsPresetVisible(PresetDto preset) => !IsPrintTab || OverprintMode || preset.Id != BuiltInOverprintPresetId;
    partial void OnSelectedPresetChanged(ChoiceOption? value) => PresetName = value?.Label ?? "";

    private void ShowLibrary(PresetSnapshotDto? snapshot)
    {
        _library = snapshot;
        RefreshPresetChoices();
    }

    private void RefreshPresetChoices()
    {
        SelectedPreset = null;
        PresetChoices.Clear();
        PresetName = PresetMessage = "";
        if (_library?.Config.Kind == PresetKind)
            foreach (var preset in _library.Config.Presets.Where(IsPresetVisible))
                PresetChoices.Add(new(preset.Id, preset.Name));
        if (IsPlainPrint && PresetChoices.Count == 0)
            PresetChoices.Add(new(DailyPrintPresetId, "日常打印"));
        SelectedPreset = PresetChoices.FirstOrDefault();
    }

    [RelayCommand]
    private Task OpenPresetManagerAsync() => _dialogs.ShowPresetManagerAsync(this);

    [RelayCommand]
    private void ApplyPreset()
    {
        if (!CapabilitiesReady) return;
        if (IsPlainPrint && SelectedPreset?.Value == DailyPrintPresetId && Capabilities is { } caps)
        {
            var defaults = DeviceChoices.ForPrint(caps, 1, false, false, null, null, "fit");
            Copies = defaults.CopiesMin;
            Duplex = defaults.Duplex;
            Color = defaults.Color;
            SelectedTray = TrayChoices.FirstOrDefault(t => t.Value == defaults.PaperTray);
            SelectedPrintSize = PrintSizeChoices.FirstOrDefault(s => s.Value == defaults.Size?.Key);
            SelectedScaling = ScalingChoices.First(s => s.Value == (caps.PrintOptions?.ScalingModes.Contains("fit") == true ? "fit" : "none"));
            SelectedPageRange = PageRangeChoices[0];
            SelectedOrientation = OrientationChoices[0];
            SelectedNUp = NUpChoices[0];
            PresetMessage = "已应用日常打印设置，请确认参数。";
            return;
        }
        if (_library?.Config.Kind != PresetKind) return;
        var item = _library.Config.Presets.FirstOrDefault(p => p.Id == SelectedPreset?.Value && IsPresetVisible(p));
        if (item == null) { PresetMessage = "请选择预设。"; return; }
        var ok = IsScanTab ? ApplyScanPreset(item) : ApplyPrintPreset(item);
        PresetMessage = ok ? $"已应用「{item.Name}」，请确认参数。" : "当前设备不支持该预设，参数未变。";
    }

    private PresetDto CapturePreset(string id, string name)
    {
        if (IsScanTab && ScanBlockReason == null && SelectedScanSize != null)
            return new(id, name, PaperSource, ShowCustomScan ? null : SelectedScanSize.Value,
                ShowCustomScan ? (double)ScanWidth : null, ShowCustomScan ? (double)ScanHeight : null,
                Dpi, ColorMode, JpegQuality, HasLimit && PageLimit > 0 ? PageLimit : null,
                Brightness, Contrast, AutoDeskew, AutoCrop, SkipBlankPages);
        if (IsPrintTab && PrintBlockReason == null && SelectedPrintSize != null)
        {
            var paper = CurrentPrintLayout().Paper;
            return new(id, name, WidthMm: paper.WidthMm, HeightMm: paper.HeightMm, PaperTray: PaperTray,
                Copies: OverprintMode ? 1 : Copies, Color: Color, Duplex: OverprintMode ? false : Duplex,
                DuplexEdge: OverprintMode || !Duplex ? null : SelectedEdge?.Value ?? "longEdge",
                Scaling: OverprintMode ? "none" : SelectedScaling?.Value);
        }
        throw new InvalidOperationException("请先检查设备参数。");
    }

    [RelayCommand]
    private async Task ManagePresetsAsync(string operation)
    {
        if (_client is not IPresetClient client || !CapabilitiesReady) return;
        var generation = ++_libraryGeneration;
        var deviceGeneration = _capabilitiesGeneration;
        var overprint = OverprintMode;
        bool Current() => !_disposed && generation == _libraryGeneration && deviceGeneration == _capabilitiesGeneration &&
            overprint == OverprintMode;
        var kind = PresetKind;
        var snapshot = _library;
        var action = "replace";
        object? config = null;
        try
        {
            if (operation == "read") action = "read";
            else if (snapshot == null || snapshot.Config.Kind != kind) { PresetMessage = "请先刷新预设。"; return; }
            else if (operation == "reset")
            {
                if (!await _dialogs.ConfirmAsync("恢复默认", "移除这组自定义预设并恢复出厂预设？")) return;
                action = "reset";
            }
            else if (operation == "export")
            {
                var path = await _dialogs.SavePresetFileAsync($"{kind}-presets.json");
                if (path == null || !Current()) return;
                var json = JsonSerializer.Serialize(snapshot.Config, new JsonSerializerOptions(JsonSerializerDefaults.Web)
                {
                    WriteIndented = true, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
                    Encoder = System.Text.Encodings.Web.JavaScriptEncoder.Create(System.Text.Unicode.UnicodeRanges.All)
                });
                await File.WriteAllTextAsync(path, json, _cts.Token);
                if (Current()) PresetMessage = "已导出预设。";
                return;
            }
            else if (operation == "import")
            {
                var path = await _dialogs.PickPresetFileAsync();
                if (path == null || !Current()) return;
                if (new FileInfo(path).Length > 1024 * 1024) throw new InvalidDataException("预设文件不能超过 1 MB。");
                config = JsonSerializer.Deserialize<JsonElement>(await File.ReadAllTextAsync(path, _cts.Token),
                    new JsonSerializerOptions { AllowDuplicateProperties = false });
                if (!await _dialogs.ConfirmAsync("导入预设", $"用 {Path.GetFileName(path)} 替换本机当前组预设？")) return;
            }
            else
            {
                var items = snapshot.Config.Presets.ToList();
                var item = items.SingleOrDefault(p => p.Id == SelectedPreset?.Value && IsPresetVisible(p));
                if (operation != "new" && item == null) { PresetMessage = "请先选择预设。"; return; }
                if (operation == "delete")
                {
                    if (!await _dialogs.ConfirmAsync("删除预设", $"确认删除「{item!.Name}」？")) return;
                    items.Remove(item);
                }
                else
                {
                    var name = PresetName.Trim();
                    var id = operation == "update" ? item!.Id : Guid.NewGuid().ToString("N");
                    if (name.Length == 0 || items.Any(p => p.Id != id && string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)))
                    { PresetMessage = "请输入不重复的预设名称。"; return; }
                    var next = operation == "copy" ? item! with { Name = name, Id = id } : CapturePreset(id, name);
                    if (operation == "update")
                    {
                        if (!await _dialogs.ConfirmAsync("覆盖预设", $"用当前参数覆盖「{item!.Name}」？")) return;
                        items[items.IndexOf(item)] = next;
                    }
                    else items.Add(next);
                }
                config = snapshot.Config with { Presets = items.ToArray() };
            }
            if (!Current()) return;
            var result = await client.PresetsAsync(kind, action, snapshot?.Revision, config, _cts.Token);
            if (!Current()) return;
            ShowLibrary(result);
            if (action != "read") PresetMessage = "本机预设已更新。";
        }
        catch (Exception ex) { if (Current()) PresetMessage = FormatError(ex); }
    }
}
