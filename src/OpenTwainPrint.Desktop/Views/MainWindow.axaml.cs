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
    }

    public MainWindow(OfficeViewModel vm) : this()
    {
        DataContext = vm;
    }

    private void OnCalibrationExpanded(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (CalibrationExpander.IsExpanded)
                CalibrationExpander.BringIntoView();
        }, DispatcherPriority.Loaded);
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
