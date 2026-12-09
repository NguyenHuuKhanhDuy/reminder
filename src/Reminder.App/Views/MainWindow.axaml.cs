using Avalonia.Controls;

namespace Reminder.App.Views;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
    }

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
