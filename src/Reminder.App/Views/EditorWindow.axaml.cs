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
        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape && DataContext is EditorViewModel vm) { vm.CancelCommand.Execute(null); e.Handled = true; }
        };
    }
}
