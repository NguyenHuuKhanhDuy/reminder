using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Reminder.App.ViewModels;

namespace Reminder.App.Views;

public partial class ToastWindow : Window
{
    public ToastWindow()
    {
        InitializeComponent();
        Opened += (_, _) => PlaceBottomRight();
    }

    private void PlaceBottomRight()
    {
        var screen = Screens.Primary ?? Screens.All[0];
        var area = screen.WorkingArea;
        var w = (int)(Width * screen.Scaling);
        var h = (int)(Height * screen.Scaling);
        Position = new PixelPoint(area.Right - w - (int)(6 * screen.Scaling), area.Bottom - h - (int)(6 * screen.Scaling));
    }

    private void OnClose(object? sender, RoutedEventArgs e)
    {
        if (DataContext is UpdateViewModel vm) vm.LaterCommand.Execute(null);
        Close();
    }

    private void OnUpdateNow(object? sender, RoutedEventArgs e)
    {
        if (DataContext is UpdateViewModel vm) { vm.ShowDialogCommand.Execute(null); vm.UpdateNowCommand.Execute(null); }
        Close();
    }
}
