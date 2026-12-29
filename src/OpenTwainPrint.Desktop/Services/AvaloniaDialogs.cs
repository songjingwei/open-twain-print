using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Styling;
using OpenTwainPrint.Desktop.Views;

namespace OpenTwainPrint.Desktop.Services;

public sealed class AvaloniaDialogs(Window owner) : IDesktopDialogs
{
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
        var result = await dialog.ShowDialog<bool?>(owner).ConfigureAwait(true);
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
        await dialog.ShowDialog(owner).ConfigureAwait(true);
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

    public async Task<IReadOnlyList<string>> PickPrintFilesAsync()
    {
        var files = await owner.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "选择要打印的 PDF 或图片",
            AllowMultiple = true,
            FileTypeFilter =
            [
                new FilePickerFileType("PDF 与图片") { Patterns = ["*.pdf", "*.jpg", "*.jpeg", "*.png"] },
                new FilePickerFileType("PDF") { Patterns = ["*.pdf"] },
                new FilePickerFileType("图片") { Patterns = ["*.jpg", "*.jpeg", "*.png"] },
            ],
        }).ConfigureAwait(true);
        return files.Select(f => f.TryGetLocalPath()).Where(p => !string.IsNullOrEmpty(p)).Cast<string>().ToArray();
    }

    public async Task<string?> PickPresetFileAsync()
    {
        var files = await owner.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "导入预设", AllowMultiple = false,
            FileTypeFilter = [new FilePickerFileType("JSON") { Patterns = ["*.json"] }]
        });
        return files.FirstOrDefault()?.TryGetLocalPath();
    }

    public Task<string?> SavePresetFileAsync(string name) => SaveAsync("导出预设", name, "json", "JSON", ["*.json"]);

    public Task<string?> PickSaveJpegAsync(string suggestedName) =>
        SaveAsync("保存当前扫描页 JPG", suggestedName, "jpg", "JPEG", ["*.jpg", "*.jpeg"]);

    public Task<string?> PickSavePngAsync(string suggestedName) =>
        SaveAsync("保存当前扫描页 PNG", suggestedName, "png", "PNG", ["*.png"]);

    public Task<string?> PickSavePdfAsync(string suggestedName) =>
        SaveAsync("保存扫描为 PDF", suggestedName, "pdf", "PDF", ["*.pdf"]);

    private async Task<string?> SaveAsync(string title, string name, string ext, string type, string[] patterns)
    {
        var file = await owner.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = title,
            SuggestedFileName = name,
            DefaultExtension = ext,
            FileTypeChoices = [new FilePickerFileType(type) { Patterns = patterns }],
        }).ConfigureAwait(true);
        return file?.TryGetLocalPath();
    }
}
