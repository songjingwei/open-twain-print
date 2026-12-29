using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Platform.Storage;

namespace OpenTwainPrint.Desktop.Services;

internal static class OverprintPdfPicker
{
    public static async Task<IReadOnlyList<string>> PickAsync()
    {
        if (Application.Current?.ApplicationLifetime is not IClassicDesktopStyleApplicationLifetime { MainWindow: { } window })
            return [];

        var files = await window.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "选择批阅痕迹 PDF",
            AllowMultiple = false,
            FileTypeFilter = [FilePickerFileTypes.Pdf],
        });
        return files.Select(file => file.TryGetLocalPath()).OfType<string>().ToArray();
    }
}
