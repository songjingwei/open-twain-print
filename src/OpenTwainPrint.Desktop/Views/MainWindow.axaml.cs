using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Threading;
using OpenTwainPrint.Desktop.Services;
using OpenTwainPrint.Desktop.ViewModels;

namespace OpenTwainPrint.Desktop.Views;

public partial class MainWindow : Window
{
    private bool _exiting;

    public MainWindow()
    {
        InitializeComponent();
        OverprintHeader.PropertyChanged += (_, change) =>
        {
            if (change.Property == IsVisibleProperty)
                Dispatcher.UIThread.Post(PrintSidebarScroll.ScrollToHome, DispatcherPriority.Loaded);
        };
    }

    public MainWindow(OfficeViewModel vm) : this()
    {
        DataContext = vm;
    }

    public void ExitDesktop()
    {
        _exiting = true;
        if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            desktop.Shutdown();
        else
            Close();
    }

    public void ShowFromTray()
    {
        Show();
        WindowState = WindowState.Normal;
        Activate();
    }

    protected override void OnClosing(WindowClosingEventArgs e)
    {
        if (_exiting || !TraySupport.IsAvailable())
        {
            base.OnClosing(e);
            return;
        }

        e.Cancel = true;
        Hide();
    }
}
