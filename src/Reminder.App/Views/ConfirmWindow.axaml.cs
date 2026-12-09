using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace Reminder.App.Views;

public partial class ConfirmWindow : Window
{
    private readonly TaskCompletionSource<bool> _result = new();

    public ConfirmWindow() { InitializeComponent(); }

    public ConfirmWindow(string title, string message, string confirmLabel) : this()
    {
        Title = title;
        MessageText.Text = message;
        ConfirmButton.Content = confirmLabel;
        Closed += (_, _) => _result.TrySetResult(false);
        KeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };
    }

    public Task<bool> Completion => _result.Task;

    private void OnConfirm(object? sender, RoutedEventArgs e) { _result.TrySetResult(true); Close(); }
    private void OnCancel(object? sender, RoutedEventArgs e) { Close(); }
}
