using System.Globalization;
using Avalonia.Data.Converters;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Reminder.Core.Models;
using Reminder.Core.Scheduling;

namespace Reminder.App.ViewModels;

public static class Converters
{
    /// <summary>Switched-off reminders are dimmed.</summary>
    public static readonly IValueConverter OnOpacity = new FuncValueConverter<bool, double>(on => on ? 1.0 : 0.62);
}

public sealed partial class DayChip : ObservableObject
{
    public DayChip(string letter, bool on) { Letter = letter; On = on; }
    public string Letter { get; }
    public bool On { get; }
}

public sealed partial class ReminderRowViewModel : ObservableObject
{
    private static readonly string[] Letters = ["M", "T", "W", "T", "F", "S", "S"];
    private readonly Func<ReminderRowViewModel, bool, Task> _toggle;
    private readonly Action<ReminderRowViewModel> _edit;
    private readonly Func<ReminderRowViewModel, Task> _delete;
    private bool _silent;

    public ReminderRowViewModel(ReminderItem item, Func<ReminderRowViewModel, bool, Task> toggle,
        Action<ReminderRowViewModel> edit, Func<ReminderRowViewModel, Task> delete)
    {
        Item = item; _toggle = toggle; _edit = edit; _delete = delete;
        Time = ReminderFormat.Time(item.Time);
        Message = item.Message;
        Label = ReminderFormat.RowLabel(item);
        Chips = Label is null
            ? Enumerable.Range(0, 7).Select(i => new DayChip(Letters[i], (item.Days & WeekdaysExtensions.FromIndex(i)) != 0)).ToList()
            : new List<DayChip>();
        _isOn = item.Enabled;
    }

    public ReminderItem Item { get; }
    public string Time { get; }
    public string Message { get; }
    public string? Label { get; }
    public bool HasLabel => Label is not null;
    public bool HasChips => Label is null;
    public IReadOnlyList<DayChip> Chips { get; }

    [ObservableProperty] private bool _isOn;

    partial void OnIsOnChanged(bool value)
    {
        if (!_silent) _ = _toggle(this, value);
    }

    /// <summary>Puts the switch back without triggering the toggle (for example when enabling needs a new date first).</summary>
    public void SetSilently(bool value)
    {
        _silent = true;
        IsOn = value;
        _silent = false;
    }

    [RelayCommand] private void Edit() => _edit(this);
    [RelayCommand] private Task Delete() => _delete(this);
}
