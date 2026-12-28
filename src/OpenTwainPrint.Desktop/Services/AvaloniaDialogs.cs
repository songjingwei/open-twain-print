using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;

namespace OpenTwainPrint.Desktop.Services;

public sealed class AvaloniaDialogs(Window owner) : IDesktopDialogs
{
    public async Task<bool> ConfirmAsync(string title, string message)
    {
        var dialog = new Window
        {
            Title = title,
            Width = 480,
            SizeToContent = SizeToContent.Height,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            CanResize = false,
        };
        var ok = new Button { Content = "确认", MinWidth = 88 };
        var cancel = new Button { Content = "取消", MinWidth = 88, IsCancel = true };
        ok.Click += (_, _) => dialog.Close(true);
        cancel.Click += (_, _) => dialog.Close(false);
        dialog.Content = new StackPanel
        {
            Margin = new Thickness(20),
            Spacing = 16,
            Children =
            {
                new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap },
                new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Spacing = 8,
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
        var dialog = new Window
        {
            Title = title,
            Width = 440,
            SizeToContent = SizeToContent.Height,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            CanResize = false,
        };
        var ok = new Button { Content = "知道了", MinWidth = 88, HorizontalAlignment = HorizontalAlignment.Right };
        ok.Click += (_, _) => dialog.Close();
        dialog.Content = new StackPanel
        {
            Margin = new Thickness(20),
            Spacing = 16,
            Children =
            {
                new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap },
                ok,
            },
        };
        await dialog.ShowDialog(owner).ConfigureAwait(true);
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
