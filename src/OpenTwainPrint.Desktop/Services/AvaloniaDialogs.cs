using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Styling;
using OpenTwainPrint.Desktop.ViewModels;
using OpenTwainPrint.Desktop.Views;

namespace OpenTwainPrint.Desktop.Services;

public sealed class AvaloniaDialogs(Window owner) : IDesktopDialogs
{
    private Window? _presetManager;

    private Window DialogOwner => _presetManager ?? owner;

    public async Task<bool> ConfirmAsync(string title, string message)
    {
        var dialog = CreateDialog(title, 480);
        var ok = ActionButton("确认", primary: true);
        var cancel = ActionButton("取消", primary: false);
        cancel.IsCancel = true;
        ok.Click += (_, _) => dialog.Close(true);
        cancel.Click += (_, _) => dialog.Close(false);
        dialog.Content = new StackPanel
        {
            Margin = new Thickness(24),
            Spacing = 20,
            Children =
            {
                new TextBlock
                {
                    Text = message,
                    TextWrapping = TextWrapping.Wrap,
                    Foreground = OfficeTheme.Ink,
                    FontSize = 14,
                    LineHeight = 22,
                },
                new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Spacing = 10,
                    HorizontalAlignment = HorizontalAlignment.Right,
                    Children = { cancel, ok },
                },
            },
        };
        var result = await dialog.ShowDialog<bool?>(DialogOwner).ConfigureAwait(true);
        return result == true;
    }

    public async Task AlertAsync(string title, string message)
    {
        var dialog = CreateDialog(title, 440);
        var ok = ActionButton("知道了", primary: true);
        ok.HorizontalAlignment = HorizontalAlignment.Right;
        ok.Click += (_, _) => dialog.Close();
        dialog.Content = new StackPanel
        {
            Margin = new Thickness(24),
            Spacing = 20,
            Children =
            {
                new TextBlock
                {
                    Text = message,
                    TextWrapping = TextWrapping.Wrap,
                    Foreground = OfficeTheme.Ink,
                    FontSize = 14,
                    LineHeight = 22,
                },
                ok,
            },
        };
        await dialog.ShowDialog(DialogOwner).ConfigureAwait(true);
    }

    private static Window CreateDialog(string title, double width)
    {
        var dialog = new Window
        {
            Title = title,
            Width = width,
            SizeToContent = SizeToContent.Height,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            CanResize = false,
            Background = Brushes.White,
        };
        OfficeTheme.Apply(dialog);
        return dialog;
    }

    private static Button ActionButton(string text, bool primary)
    {
        var button = new Button
        {
            Content = text,
            MinWidth = 104,
            MinHeight = 36,
            Padding = new Thickness(18, 0),
            HorizontalAlignment = HorizontalAlignment.Right,
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
        };
        button.Classes.Add("dialog");
        button.Classes.Add(primary ? "primary" : "ghost");
        var themeKey = primary ? "OtpPrimaryButtonTheme" : "OtpGhostButtonTheme";
        if (Application.Current?.TryGetResource(themeKey, Application.Current.ActualThemeVariant, out var theme) == true
            && theme is ControlTheme controlTheme)
        {
            button.Theme = controlTheme;
        }
        return button;
    }

    public Task<IReadOnlyList<string>> PickPrintFilesAsync() => PickFilesAsync(owner,
        "选择要打印的 PDF 或图片", true,
        new FilePickerFileType("PDF 与图片") { Patterns = ["*.pdf", "*.jpg", "*.jpeg", "*.png"] },
        new FilePickerFileType("PDF") { Patterns = ["*.pdf"] },
        new FilePickerFileType("图片") { Patterns = ["*.jpg", "*.jpeg", "*.png"] });

    public async Task<string?> PickPresetFileAsync()
    {
        var files = await PickFilesAsync(DialogOwner, "导入预设", false,
            new FilePickerFileType("JSON") { Patterns = ["*.json"] });
        return files.FirstOrDefault();
    }

    public Task<string?> SavePresetFileAsync(string name) =>
        SaveAsync(DialogOwner, "导出预设", name, "json", "JSON", ["*.json"]);

    public Task<string?> PickSaveJpegAsync(string suggestedName) =>
        SaveAsync(owner, "保存当前扫描页 JPG", suggestedName, "jpg", "JPEG", ["*.jpg", "*.jpeg"]);

    public Task<string?> PickSavePngAsync(string suggestedName) =>
        SaveAsync(owner, "保存当前扫描页 PNG", suggestedName, "png", "PNG", ["*.png"]);

    public Task<string?> PickSavePdfAsync(string suggestedName) =>
        SaveAsync(owner, "保存扫描为 PDF", suggestedName, "pdf", "PDF", ["*.pdf"]);

    public async Task ShowPresetManagerAsync(object viewModel)
    {
        if (viewModel is not OfficeViewModel vm || _presetManager is not null)
            return;
        var dialog = CreateDialog("管理预设", 460);
        dialog.DataContext = vm;
        var close = ActionButton("关闭", primary: false);
        close.IsCancel = true;
        close.HorizontalAlignment = HorizontalAlignment.Right;
        close.Click += (_, _) => dialog.Close();
        dialog.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                e.Handled = true;
                dialog.Close();
            }
        };
        var footer = new StackPanel { HorizontalAlignment = HorizontalAlignment.Right, Children = { close } };
        DockPanel.SetDock(footer, Dock.Bottom);
        dialog.Content = new DockPanel
        {
            Margin = new Thickness(20, 16, 20, 20),
            LastChildFill = true,
            Children =
            {
                footer,
                new PresetManagerView { DataContext = vm, Margin = new Thickness(0, 0, 0, 12) },
            },
        };
        _presetManager = dialog;
        dialog.Closed += (_, _) =>
        {
            if (ReferenceEquals(_presetManager, dialog))
                _presetManager = null;
            owner.Activate();
        };
        try
        {
            await dialog.ShowDialog(owner).ConfigureAwait(true);
        }
        finally
        {
            if (ReferenceEquals(_presetManager, dialog))
                _presetManager = null;
            owner.Activate();
        }
    }

    private static async Task<IReadOnlyList<string>> PickFilesAsync(Window host, string title, bool multiple, params FilePickerFileType[] types)
    {
        var files = await host.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = title,
            AllowMultiple = multiple,
            FileTypeFilter = types,
        }).ConfigureAwait(true);
        return files.Select(f => f.TryGetLocalPath()).Where(p => !string.IsNullOrEmpty(p)).Cast<string>().ToArray();
    }

    private static async Task<string?> SaveAsync(Window host, string title, string name, string ext, string type, string[] patterns)
    {
        var file = await host.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = title,
            SuggestedFileName = name,
            DefaultExtension = ext,
            FileTypeChoices = [new FilePickerFileType(type) { Patterns = patterns }],
        }).ConfigureAwait(true);
        return file?.TryGetLocalPath();
    }
}
