using Avalonia.Controls;
using Avalonia.Interactivity;
using Reminder.App.ViewModels;

namespace Reminder.App.Views;

public partial class UpdateWindow : Window
{
    public UpdateWindow() { InitializeComponent(); }

    /// <summary>"Remind me later" / "Restart later": the banner is dismissed for this version and the dialog closes.</summary>
    private void OnLater(object? sender, RoutedEventArgs e)
    {
        if (DataContext is UpdateViewModel vm && !vm.IsReady) vm.LaterCommand.Execute(null);
        Close();
    }
}
