using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;
using OpenTwainPrint.Client;
using OpenTwainPrint.Desktop.Services;
using OpenTwainPrint.Desktop.ViewModels;
using OpenTwainPrint.Desktop.Views;
using System.Diagnostics;

namespace OpenTwainPrint.Desktop;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        DesktopArgs parsed;
        try
        {
            parsed = DesktopArgs.Parse(args);
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex.Message);
            return 2;
        }

        return AppBuilder.Configure(() => new App(parsed))
            .UsePlatformDetect()
            .WithInterFont()
            .StartWithClassicDesktopLifetime(args);
    }
}

internal sealed class App : Application
{
    private readonly DesktopArgs _args;
    private OfficeViewModel? _vm;
    private ParentProcessWatcher? _parentWatch;
    private TrayIcon? _tray;

    public App(DesktopArgs args) => _args = args;

    public override void Initialize()
    {
        Styles.Add(new FluentTheme());
        RequestedThemeVariant = ThemeVariant.Light;
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var client = new AgentClient(new AgentClientOptions { BaseUrl = _args.AgentUrl });
            var window = new MainWindow();
            var dialogs = new AvaloniaDialogs(window);
            _vm = new OfficeViewModel(client, dialogs) { AgentUrlText = _args.AgentUrl.ToString() };
            window.DataContext = _vm;
            desktop.MainWindow = window;
            InstallTray(desktop, window);
            desktop.ShutdownMode = TraySupport.IsAvailable()
                ? ShutdownMode.OnExplicitShutdown
                : ShutdownMode.OnMainWindowClose;
            desktop.ShutdownRequested += (_, _) => _ = ShutdownUiAsync();
            WatchParent(desktop, _args.ParentPid);
            window.Opened += (_, _) => _ = _vm.StartAsync();
        }

        base.OnFrameworkInitializationCompleted();
    }

    private void InstallTray(IClassicDesktopStyleApplicationLifetime desktop, MainWindow window)
    {
        try
        {
            var menu = new NativeMenu();
            var open = new NativeMenuItem("打开");
            open.Click += (_, _) => window.ShowFromTray();
            var exit = new NativeMenuItem("退出桌面");
            exit.Click += (_, _) =>
            {
                // Close the office UI only. The Agent keeps running jobs.
                window.ExitDesktop();
            };
            menu.Add(open);
            menu.Add(exit);
            _tray = new TrayIcon
            {
                ToolTipText = "OpenTwainPrint 办公客户端（退出桌面不会停止后台任务）",
                Menu = menu,
                IsVisible = true,
                Icon = LoadIcon(),
            };
            _tray.Clicked += (_, _) => window.ShowFromTray();
            TrayIcon.SetIcons(this, [_tray]);
        }
        catch
        {
            desktop.ShutdownMode = ShutdownMode.OnMainWindowClose;
        }
    }

    private static WindowIcon? LoadIcon()
    {
        try
        {
            var uri = new Uri("avares://OpenTwainPrint.Desktop/Assets/app.ico");
            using var stream = AssetLoader.Open(uri);
            return new WindowIcon(stream);
        }
        catch
        {
            return null;
        }
    }

    private void WatchParent(IClassicDesktopStyleApplicationLifetime desktop, int parentPid)
    {
        if (parentPid <= 0)
            return;

        void Exit() => Dispatcher.UIThread.Post(() => desktop.Shutdown());

        try
        {
            var parent = Process.GetProcessById(parentPid);
            parent.EnableRaisingEvents = true;
            parent.Exited += (_, _) => Exit();
            if (parent.HasExited)
            {
                Exit();
                return;
            }
        }
        catch (ArgumentException)
        {
            Exit();
            return;
        }
        catch (InvalidOperationException)
        {
            Exit();
            return;
        }

        _parentWatch = new ParentProcessWatcher(parentPid, Exit);
    }

    private async Task ShutdownUiAsync()
    {
        _parentWatch?.Dispose();
        if (_tray is not null)
            _tray.IsVisible = false;
        if (_vm is not null)
            await _vm.DisposeAsync().ConfigureAwait(true);
    }
}
