namespace OpenTwainPrint.Desktop.Services;

public interface IDesktopDialogs
{
    Task<bool> ConfirmAsync(string title, string message);
    Task AlertAsync(string title, string message);
    Task<string?> PickPdfAsync();
    Task<string?> PickSaveJpegAsync(string suggestedName);
}
