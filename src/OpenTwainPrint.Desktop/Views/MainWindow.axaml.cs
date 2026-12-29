using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using OpenTwainPrint.Desktop.Services;
using OpenTwainPrint.Desktop.ViewModels;

namespace OpenTwainPrint.Desktop.Views;

public partial class MainWindow : Window
{
    private bool _exiting;

    public MainWindow()
    {
        InitializeComponent();
        PrintOverprintHeader.PropertyChanged += (_, change) =>
        {
            if (change.Property == IsVisibleProperty)
                PrintSettingsScroll.ScrollToHome();
        };
    }

    public MainWindow(OfficeViewModel vm) : this()
    {
        DataContext = vm;
    }

    private async void OnPrintFooterAction(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not OfficeViewModel { CanUsePrintAction: true } vm) return;
        if (vm.SelectedDevice is null)
        {
            PrintDevicePicker.Focus();
            PrintDevicePicker.IsDropDownOpen = true;
            return;
        }

        var command = vm.IsOverprint ? vm.StartOverprintCommand : vm.StartPrintCommand;
        if (command.CanExecute(null)) await command.ExecuteAsync(null);
    }

    private void OnPrintDragOver(object? sender, DragEventArgs e)
    {
        var acceptsFiles = DataContext is OfficeViewModel { IsPrintTab: true, Busy: false } &&
            e.DataTransfer.Contains(DataFormat.File);
        e.DragEffects &= acceptsFiles ? DragDropEffects.Copy : DragDropEffects.None;
        PrintDropSurface.Classes.Set("drag-active", e.DragEffects == DragDropEffects.Copy);
        e.Handled = true;
    }

    private void OnPrintDragLeave(object? sender, DragEventArgs e) => PrintDropSurface.Classes.Remove("drag-active");

    private async void OnPrintDrop(object? sender, DragEventArgs e)
    {
        PrintDropSurface.Classes.Remove("drag-active");
        e.Handled = true;
        if (DataContext is not OfficeViewModel { IsPrintTab: true, Busy: false } vm) return;
        var files = e.DataTransfer.TryGetFiles();
        if (files is not { Length: > 0 }) return;
        var paths = files.OfType<IStorageFile>().Select(file => file.TryGetLocalPath()).OfType<string>().ToArray();
        if (paths.Length == files.Length) await vm.DropPrintFilesAsync(paths);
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
