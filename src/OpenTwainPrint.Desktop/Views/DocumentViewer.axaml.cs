using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using OpenTwainPrint.Desktop.ViewModels;

namespace OpenTwainPrint.Desktop.Views;

public partial class DocumentViewer : UserControl
{
    private bool _dragging;
    private Point _last;
    private Window? _fullscreenWindow;

    public DocumentViewer()
    {
        InitializeComponent();
        KeyDown += OnKeyDown;
    }

    private DocumentViewerModel? Model => DataContext as DocumentViewerModel;

    private void OnViewportSizeChanged(object? sender, SizeChangedEventArgs e) =>
        Model?.SetViewport(e.NewSize, TopLevel.GetTopLevel(this)?.RenderScaling ?? 1);

    private void OnPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        Focus();
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            return;
        _dragging = true;
        _last = e.GetPosition(this);
        e.Pointer.Capture((IInputElement?)sender);
    }

    private void OnPointerMoved(object? sender, PointerEventArgs e)
    {
        if (!_dragging || Model is null)
            return;
        var now = e.GetPosition(this);
        Model.NudgePan(now.X - _last.X, now.Y - _last.Y);
        _last = now;
    }

    private void OnPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        _dragging = false;
        e.Pointer.Capture(null);
    }

    private void OnPointerCaptureLost(object? sender, PointerCaptureLostEventArgs e) => _dragging = false;

    private void OnFullscreenClicked(object? sender, RoutedEventArgs e) => _ = ToggleFullscreenAsync();

    private async Task ToggleFullscreenAsync()
    {
        if (_fullscreenWindow is { } active)
        {
            active.Close();
            return;
        }
        if (Model is not { HasPage: true } model || TopLevel.GetTopLevel(this) is not Window owner)
            return;
        var viewer = new DocumentViewer { DataContext = model, Margin = new Thickness(16) };
        var fullscreen = new Window
        {
            Title = "文档预览",
            WindowState = WindowState.FullScreen,
            Background = OfficeTheme.Canvas,
            Content = viewer,
        };
        OfficeTheme.Apply(fullscreen);
        viewer._fullscreenWindow = fullscreen;
        viewer.FullscreenButton.Content = "退出全屏";
        fullscreen.Opened += (_, _) => viewer.Focus();
        try { await fullscreen.ShowDialog(owner); }
        finally
        {
            Model?.SetViewport(Viewport.Bounds.Size, owner.RenderScaling);
            Focus();
        }
    }

    private void OnWheel(object? sender, PointerWheelEventArgs e)
    {
        Model?.WheelZoom(e.Delta.Y);
        e.Handled = true;
    }

    private void OnDoubleTap(object? sender, RoutedEventArgs e) => Model?.ToggleFitZoom();

    private async void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (Model is null)
            return;
        switch (e.Key)
        {
            case Key.Left or Key.PageUp:
                await Model.PrevCommand.ExecuteAsync(null);
                e.Handled = true;
                break;
            case Key.Right or Key.PageDown:
                await Model.NextCommand.ExecuteAsync(null);
                e.Handled = true;
                break;
            case Key.Add or Key.OemPlus:
                Model.ZoomInCommand.Execute(null);
                e.Handled = true;
                break;
            case Key.Subtract or Key.OemMinus:
                Model.ZoomOutCommand.Execute(null);
                e.Handled = true;
                break;
            case Key.D0:
                Model.FitCommand.Execute(null);
                e.Handled = true;
                break;
            case Key.R:
                Model.RotateCommand.Execute(null);
                e.Handled = true;
                break;
            case Key.F11:
                e.Handled = true;
                await ToggleFullscreenAsync();
                break;
            case Key.Escape when _fullscreenWindow is not null:
                e.Handled = true;
                _fullscreenWindow.Close();
                break;
        }
    }
}
