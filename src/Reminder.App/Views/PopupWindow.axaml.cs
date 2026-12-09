using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Reminder.App.ViewModels;
using Reminder.Platform;

namespace Reminder.App.Views;

/// <summary>
/// Dimmed full-screen layer over the monitor under the cursor with the alert card in the middle. It is shown without being
/// activated, so it never takes keyboard focus from what the user is typing; clicking it (or an idle PC) gives it focus.
/// </summary>
public partial class PopupWindow : Window
{
    public PopupWindow()
    {
        InitializeComponent();
        Opacity = 0;
        Opened += (_, _) => PlaceOnCursorScreen();
        KeyDown += OnKey;
    }

    private void PlaceOnCursorScreen()
    {
        try
        {
            var screens = Screens;
            var cursor = WindowsCursor.Position();
            var screen = (cursor is { } c ? screens.ScreenFromPoint(new PixelPoint(c.X, c.Y)) : null) ?? screens.Primary ?? screens.All[0];
            var area = screen.WorkingArea;
            Position = area.Position;
            Width = area.Width / screen.Scaling;
            Height = area.Height / screen.Scaling;
        }
        catch (Exception) { WindowState = WindowState.Maximized; }
        Opacity = 1;
    }

    private void OnKey(object? sender, KeyEventArgs e)
    {
        if (DataContext is not PopupViewModel vm) return;
        if (e.Key == Key.Enter) { vm.DoneAllCommand.Execute(null); e.Handled = true; }
        else if (e.Key == Key.Escape) { vm.SnoozeDefault(); e.Handled = true; }
    }
}
