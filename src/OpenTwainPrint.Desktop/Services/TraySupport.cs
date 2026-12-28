using Avalonia;
using Avalonia.Controls;

namespace OpenTwainPrint.Desktop.Services;

public static class TraySupport
{
    public static bool IsAvailable()
    {
        if (Application.Current is not { } app)
            return false;
        var icons = TrayIcon.GetIcons(app);
        return icons is { Count: > 0 };
    }
}
