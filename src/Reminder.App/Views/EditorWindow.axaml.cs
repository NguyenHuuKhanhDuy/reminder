using Avalonia.Controls;
using Avalonia.Input;
using Reminder.App.ViewModels;

namespace Reminder.App.Views;

public partial class EditorWindow : Window
{
    public EditorWindow()
    {
        InitializeComponent();
        Opened += (_, _) => MessageBox.Focus();
        // Tunnel so the digits-only check runs before the TextBox inserts the text itself.
        AddHandler(TextInputEvent, OnDigitsOnly, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape && DataContext is EditorViewModel vm) { vm.CancelCommand.Execute(null); e.Handled = true; }
        };
    }

    /// <summary>The hour and minute boxes accept digits only.</summary>
    private void OnDigitsOnly(object? sender, TextInputEventArgs e)
    {
        if (e.Source is TextBox box && (box.Name is "HourBox" or "MinuteBox") && e.Text is { Length: > 0 } t && !t.All(char.IsAsciiDigit)) e.Handled = true;
    }
}
