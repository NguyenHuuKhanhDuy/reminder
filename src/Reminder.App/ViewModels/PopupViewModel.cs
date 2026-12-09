using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Reminder.Core.Scheduling;
using Reminder.Core.Services;

namespace Reminder.App.ViewModels;

public sealed class PopupItemViewModel
{
    public PopupItemViewModel(DueItem due)
    {
        Due = due;
        Header = (due.Missed ? "MISSED · " : "") + ReminderFormat.PopupHeader(due.Occurrence);
        Message = due.Reminder.Message;
        Repeat = ReminderFormat.RepeatSummary(due.Reminder);
        IsMissed = due.Missed;
        Time = ReminderFormat.Time(TimeOnly.FromDateTime(due.Occurrence));
        Ago = ReminderFormat.Distance(due.Occurrence, DateTime.Now) + " ago";
        NowLine = "Now · " + Repeat;
    }

    public DueItem Due { get; }
    public string Header { get; }
    public string Message { get; }
    public string Repeat { get; }
    public bool IsMissed { get; }
    public bool IsNow => !IsMissed;
    public string Time { get; }
    public string Ago { get; }
    public string NowLine { get; }
}

/// <summary>One popup for everything due together; items leave the list as they are dismissed.</summary>
public sealed partial class PopupViewModel : ObservableObject
{
    private readonly SchedulerService _scheduler;

    public PopupViewModel(SchedulerService scheduler) { _scheduler = scheduler; }

    public ObservableCollection<PopupItemViewModel> Items { get; } = new();
    public int[] SnoozeChoices { get; } = Reminder.Core.Models.Sounds.PopupSnoozeChoices;

    public bool IsGroup => Items.Count > 1;
    public bool IsSingle => Items.Count == 1;
    public PopupItemViewModel? First => Items.FirstOrDefault();
    public string SnoozeLabel => IsGroup ? "Snooze all" : "Snooze for";
    public string DoneLabel => IsGroup ? "All done" : "Done";
    public string GroupTitle => $"{Items.Count} reminders";
    public string GroupSub
    {
        get
        {
            var missed = Items.Count(i => i.IsMissed);
            var now = Items.Count - missed;
            var parts = new List<string>();
            if (now > 0) parts.Add($"{now} now");
            if (missed > 0) parts.Add($"{missed} missed while your PC was asleep");
            return string.Join(" · ", parts);
        }
    }

    /// <summary>Raised when the last item is gone.</summary>
    public event Action? Empty;

    public void Add(IEnumerable<DueItem> due)
    {
        foreach (var d in due)
            if (Items.All(i => i.Due.Reminder.Id != d.Reminder.Id)) Items.Add(new PopupItemViewModel(d));
        // What is due now first, then the missed ones, most recent first.
        var sorted = Items.OrderBy(i => i.IsMissed ? 1 : 0).ThenBy(i => i.IsMissed ? -i.Due.Occurrence.Ticks : i.Due.Occurrence.Ticks).ToList();
        Items.Clear();
        foreach (var i in sorted) Items.Add(i);
        Changed();
    }

    private void Changed()
    {
        OnPropertyChanged(nameof(IsGroup)); OnPropertyChanged(nameof(IsSingle)); OnPropertyChanged(nameof(First)); OnPropertyChanged(nameof(DoneLabel)); OnPropertyChanged(nameof(GroupTitle)); OnPropertyChanged(nameof(GroupSub));
        if (Items.Count == 0) Empty?.Invoke();
    }

    [RelayCommand]
    private async Task Done(PopupItemViewModel item)
    {
        Items.Remove(item);
        await _scheduler.CompleteAsync(item.Due);
        Changed();
    }

    [RelayCommand]
    private async Task DoneAll()
    {
        var all = Items.ToList();
        Items.Clear();
        foreach (var i in all) await _scheduler.CompleteAsync(i.Due);
        Changed();
    }

    /// <summary>Shared snooze applies to every remaining item.</summary>
    [RelayCommand]
    private void Snooze(int minutes)
    {
        var all = Items.ToList();
        Items.Clear();
        foreach (var i in all) _scheduler.Snooze(i.Due, minutes);
        Changed();
    }

    /// <summary>Esc: snooze with the reminder's own default.</summary>
    public void SnoozeDefault()
    {
        var all = Items.ToList();
        Items.Clear();
        foreach (var i in all) _scheduler.Snooze(i.Due, i.Due.Reminder.SnoozeMinutes);
        Changed();
    }
}
