using Avalonia.Controls;
using Avalonia.Markup.Xaml.Styling;
using Avalonia.Media;

namespace OpenTwainPrint.Desktop.Views;

internal static class OfficeTheme
{
    public static readonly IBrush Canvas = new SolidColorBrush(Color.Parse("#F5F5F7"));
    public static readonly IBrush Ink = new SolidColorBrush(Color.Parse("#1D1D1F"));
    public static readonly IBrush InkMuted = new SolidColorBrush(Color.Parse("#65656B"));
    public static readonly IBrush Accent = new SolidColorBrush(Color.Parse("#0F766E"));
    public static readonly IBrush Line = new SolidColorBrush(Color.Parse("#E1E3E7"));

    public static void Apply(Window window)
    {
        window.Classes.Add("office");
        window.Styles.Add(new StyleInclude(new Uri("avares://OpenTwainPrint.Desktop/"))
        {
            Source = new Uri("avares://OpenTwainPrint.Desktop/Views/OfficeStyles.axaml"),
        });
    }
}
