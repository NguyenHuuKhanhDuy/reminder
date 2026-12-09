using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;

namespace Reminder.App.Views;

public partial class ConfirmWindow : Window
{
    private readonly TaskCompletionSource<bool> _result = new();

    public ConfirmWindow() { InitializeComponent(); }

    public ConfirmWindow(string title, string name, string detail, string confirmLabel) : this()
    {
        Title = title;
        TitleText.Text = title;
        NameText.Text = name;
        DetailText.Text = detail;
        ConfirmButton.Content = confirmLabel;
        Closed += (_, _) => _result.TrySetResult(false);
        KeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };
        // The safe choice has focus: Enter cancels, destroying needs a deliberate click.
        Opened += (_, _) => Dispatcher.UIThread.Post(() => CancelButton.Focus());
    }

    public Task<bool> Completion => _result.Task;

    private void OnConfirm(object? sender, RoutedEventArgs e) { _result.TrySetResult(true); Close(); }
    private void OnCancel(object? sender, RoutedEventArgs e) { Close(); }
}
