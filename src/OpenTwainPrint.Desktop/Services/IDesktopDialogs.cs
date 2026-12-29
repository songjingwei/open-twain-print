namespace OpenTwainPrint.Desktop.Services;

public interface IDesktopDialogs
{
    Task<bool> ConfirmAsync(string title, string message);
    Task AlertAsync(string title, string message);
    Task<IReadOnlyList<string>> PickPrintFilesAsync();
    Task<string?> PickSaveJpegAsync(string suggestedName);
    Task<string?> PickSavePngAsync(string suggestedName);
    Task<string?> PickPresetFileAsync() => Task.FromResult<string?>(null);
    Task<string?> SavePresetFileAsync(string name) => Task.FromResult<string?>(null);
    Task<string?> PickSavePdfAsync(string suggestedName);
    Task ShowPresetManagerAsync(object viewModel) => Task.CompletedTask;
}
