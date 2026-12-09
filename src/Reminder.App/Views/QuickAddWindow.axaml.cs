using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
using Reminder.App.ViewModels;

namespace Reminder.App.Views;

/// <summary>Small centred box for Ctrl+Alt+R. Enter saves, Esc cancels; it closes when it loses focus only after a save or cancel.</summary>
public partial class QuickAddWindow : Window
{
    public QuickAddWindow()
    {
        InitializeComponent();
        Opened += (_, _) => Dispatcher.UIThread.Post(() => { Activate(); MessageBox.Focus(); });
        KeyDown += (_, e) =>
        {
            if (DataContext is not QuickAddViewModel vm) return;
            if (e.Key == Key.Enter) { vm.SaveCommand.Execute(null); e.Handled = true; }
            else if (e.Key == Key.Escape) { vm.CancelCommand.Execute(null); e.Handled = true; }
        };
        DataContextChanged += (_, _) =>
        {
            if (DataContext is QuickAddViewModel vm)
                vm.FocusTimeRequested += () => { TimeBox.Focus(); TimeBox.SelectAll(); };
        };
    }
}
