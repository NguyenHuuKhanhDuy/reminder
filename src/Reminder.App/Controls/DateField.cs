using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Automation;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;

namespace Reminder.App.Controls;

/// <summary>
/// The design's date field: a box with the chosen date and a calendar button; a popup right below holds a month header with
/// previous/next, Monday-first weekdays, a 6 x 7 grid and Today / Tomorrow shortcuts. Past days are greyed out and cannot be picked.
/// </summary>
public sealed class DateField : UserControl
{
    public static readonly StyledProperty<DateTime?> SelectedDateProperty =
        AvaloniaProperty.Register<DateField, DateTime?>(nameof(SelectedDate), defaultBindingMode: Avalonia.Data.BindingMode.TwoWay);
    public static readonly StyledProperty<DateTime> TodayProperty =
        AvaloniaProperty.Register<DateField, DateTime>(nameof(Today), DateTime.Today);
    public static readonly StyledProperty<bool> HasErrorProperty = AvaloniaProperty.Register<DateField, bool>(nameof(HasError));

    private static readonly string[] Months = CultureInfo.InvariantCulture.DateTimeFormat.MonthNames;
    private static readonly string[] Weekdays = ["Mo", "Tu", "We", "Th", "Fr", "Sa", "Su"];

    private readonly Border _box = new();
    private readonly TextBlock _label = new();
    private readonly Popup _popup = new();
    private readonly TextBlock _monthText = new();
    private readonly UniformGrid _grid = new() { Columns = 7 };
    private DateTime _month; // first day of the month on show

    public DateField()
    {
        _month = Month(SelectedDate ?? Today);
        var button = new Button { Classes = { "datebox" }, HorizontalAlignment = HorizontalAlignment.Stretch };
        AutomationProperties.SetName(button, "Choose date");
        _label.VerticalAlignment = VerticalAlignment.Center;
        _label.FontSize = 14;
        var chip = new Border
        {
            Width = 30, Height = 30, CornerRadius = new CornerRadius(6), Classes = { "chip" },
            Child = new Icon { Width = 16, Height = 16, Classes = { "chipicon" }, Data = (Geometry)Application.Current!.FindResource("IconCalendar")!, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
        };
        var row = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(chip, Dock.Right);
        row.Children.Add(chip);
        row.Children.Add(_label);
        button.Content = row;
        button.Click += (_, _) => Toggle();
        _box.Child = button;

        _popup.PlacementTarget = button;
        _popup.Placement = PlacementMode.BottomEdgeAlignedLeft;
        _popup.VerticalOffset = 6;
        _popup.IsLightDismissEnabled = true;
        _popup.Closed += (_, _) => _box.Classes.Set("open", false);
        _popup.Child = BuildCalendar();

        var host = new Panel();
        host.Children.Add(_box);
        host.Children.Add(_popup);
        Content = host;
        UpdateLabel();
    }

    public DateTime? SelectedDate { get => GetValue(SelectedDateProperty); set => SetValue(SelectedDateProperty, value); }
    public DateTime Today { get => GetValue(TodayProperty); set => SetValue(TodayProperty, value); }
    public bool HasError { get => GetValue(HasErrorProperty); set => SetValue(HasErrorProperty, value); }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == SelectedDateProperty) { UpdateLabel(); if (_popup.IsOpen) Rebuild(); }
        else if (change.Property == HasErrorProperty) _box.Classes.Set("error", HasError);
        else if (change.Property == TodayProperty && _popup.IsOpen) Rebuild();
    }

    private static DateTime Month(DateTime d) => new(d.Year, d.Month, 1);

    private void UpdateLabel() =>
        _label.Text = SelectedDate is { } d ? d.ToString("ddd, MMM d, yyyy", CultureInfo.InvariantCulture) : "Pick a date";

    private void Toggle()
    {
        if (_popup.IsOpen) { _popup.IsOpen = false; return; }
        _month = Month(SelectedDate ?? Today);
        Rebuild();
        _box.Classes.Set("open", true);
        _popup.IsOpen = true;
    }

    private Control BuildCalendar()
    {
        var prev = NavButton("IconChevLeft", "Previous month", () => { _month = _month.AddMonths(-1); Rebuild(); });
        var next = NavButton("IconChevRight", "Next month", () => { _month = _month.AddMonths(1); Rebuild(); });
        _monthText.FontSize = 15; _monthText.FontWeight = FontWeight.SemiBold; _monthText.Margin = new Thickness(6, 0, 0, 0);
        _monthText.VerticalAlignment = VerticalAlignment.Center;
        var nav = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2 };
        nav.Children.Add(prev); nav.Children.Add(next);
        var header = new DockPanel();
        DockPanel.SetDock(nav, Dock.Right);
        header.Children.Add(nav);
        header.Children.Add(_monthText);

        var weekdays = new UniformGrid { Columns = 7 };
        foreach (var w in Weekdays)
            weekdays.Children.Add(new TextBlock
            {
                Text = w, FontSize = 11, FontWeight = FontWeight.SemiBold, Foreground = Brush.Parse("#71717A"), Height = 24,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, TextAlignment = TextAlignment.Center,
            });

        var footer = new DockPanel { Margin = new Thickness(0, 4, 0, 0) };
        var today = LinkButton("Today", () => Pick(Today.Date));
        var tomorrow = LinkButton("Tomorrow", () => Pick(Today.Date.AddDays(1)));
        DockPanel.SetDock(tomorrow, Dock.Right);
        footer.Children.Add(tomorrow); footer.Children.Add(today);
        var footerBox = new Border { BorderBrush = Brush.Parse("#ECECE8"), BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(4, 6, 4, 0), Child = footer };

        var stack = new StackPanel { Spacing = 8 };
        stack.Children.Add(header); stack.Children.Add(weekdays); stack.Children.Add(_grid); stack.Children.Add(footerBox);
        return new Border
        {
            Width = 316, Padding = new Thickness(12), CornerRadius = new CornerRadius(12), Background = Brushes.White,
            BorderBrush = (IBrush)Application.Current!.FindResource("Line")!, BorderThickness = new Thickness(1),
            BoxShadow = BoxShadows.Parse("0 12 32 0 #29000000"), Child = stack,
        };
    }

    private static Button NavButton(string icon, string name, Action click)
    {
        var b = new Button
        {
            Width = 32, Height = 32, MinHeight = 32, Padding = new Thickness(0), Classes = { "ghost" },
            HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center,
            Content = new Icon { Width = 16, Height = 16, Data = (Geometry)Application.Current!.FindResource(icon)!, Stroke = Brush.Parse("#3F3F46") },
        };
        AutomationProperties.SetName(b, name);
        b.Click += (_, _) => click();
        return b;
    }

    private static Button LinkButton(string text, Action click)
    {
        var b = new Button { Content = text, Classes = { "link" }, Height = 30, Padding = new Thickness(6, 0) };
        b.Click += (_, _) => click();
        return b;
    }

    private void Pick(DateTime date)
    {
        if (date.Date < Today.Date) return;
        SelectedDate = date.Date;
        _popup.IsOpen = false;
    }

    private void Rebuild()
    {
        _monthText.Text = $"{Months[_month.Month - 1]} {_month.Year}";
        _grid.Children.Clear();
        var start = _month.AddDays(-(((int)_month.DayOfWeek + 6) % 7)); // Monday on or before the 1st
        for (var i = 0; i < 42; i++)
        {
            var d = start.AddDays(i);
            var past = d < Today.Date;
            var sel = SelectedDate?.Date == d;
            var b = new Button { Content = d.Day.ToString(CultureInfo.InvariantCulture), Classes = { "cell" }, IsEnabled = !past };
            if (d.Month != _month.Month) b.Classes.Add("other");
            if (d == Today.Date) b.Classes.Add("today");
            if (sel) b.Classes.Add("sel");
            AutomationProperties.SetName(b, d.ToString("dddd, MMMM d, yyyy", CultureInfo.InvariantCulture));
            var captured = d;
            b.Click += (_, _) => Pick(captured);
            _grid.Children.Add(b);
        }
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Escape && _popup.IsOpen) { _popup.IsOpen = false; e.Handled = true; }
        base.OnKeyDown(e);
    }
}
