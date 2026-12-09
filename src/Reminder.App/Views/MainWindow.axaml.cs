using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Reminder.App.ViewModels;

namespace Reminder.App.Views;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
    }

    private FlyoutBase? _openMenu;

    private void OnRowMenuOpened(object? sender, EventArgs e) { _openMenu = sender as FlyoutBase; SetOpen(sender, true); }
    private void OnMenuItemClick(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        // Close after the button has run its command: closing detaches it from the row and drops its DataContext.
        var menu = _openMenu;
        Avalonia.Threading.Dispatcher.UIThread.Post(() => menu?.Hide());
    }

    private void OnRowMenuClosed(object? sender, EventArgs e) { _openMenu = null; SetOpen(sender, false); }

    private static void SetOpen(object? sender, bool open)
    {
        if (sender is FlyoutBase { Target: { } t } && t.DataContext is ReminderRowViewModel row) row.MenuOpen = open;
    }

    private void OnSoundOpened(object? sender, EventArgs e) => SoundLink.Classes.Set("open", true);
    private void OnSoundClosed(object? sender, EventArgs e) => SoundLink.Classes.Set("open", false);

    /// <summary>Returns true when the close should hide the window to the tray instead of exiting. Set by the shell.</summary>
    public Func<bool>? HideInsteadOfClose { get; set; }
    public Action? RequestExit { get; set; }
    public bool IsExiting { get; set; }

    protected override void OnClosing(WindowClosingEventArgs e)
    {
        if (!IsExiting)
        {
            e.Cancel = true;
            if (HideInsteadOfClose?.Invoke() ?? true) Hide();
            else RequestExit?.Invoke();
        }
        base.OnClosing(e);
    }
}
