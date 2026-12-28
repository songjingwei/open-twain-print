using Avalonia.Controls;
using Avalonia.Markup.Xaml.Styling;
using Avalonia.Media;

namespace OpenTwainPrint.Desktop.Views;

internal static class OfficeTheme
{
    public static readonly IBrush Canvas = new SolidColorBrush(Color.Parse("#F4FBFA"));
    public static readonly IBrush Ink = new SolidColorBrush(Color.Parse("#134E4A"));
    public static readonly IBrush InkMuted = new SolidColorBrush(Color.Parse("#3F5E5B"));
    public static readonly IBrush Accent = new SolidColorBrush(Color.Parse("#0F766E"));
    public static readonly IBrush Line = new SolidColorBrush(Color.Parse("#CCE7E4"));

    public static void Apply(Window window)
    {
        window.Classes.Add("office");
        window.Styles.Add(new StyleInclude(new Uri("avares://OpenTwainPrint.Desktop/"))
        {
            Source = new Uri("avares://OpenTwainPrint.Desktop/Views/OfficeStyles.axaml"),
        });
    }
}
