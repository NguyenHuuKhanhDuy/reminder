using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Reminder.Core.Interfaces;
using Reminder.Core.Models;
using Reminder.Core.Scheduling;
using Reminder.Core.Services;

namespace Reminder.App.ViewModels;

public sealed partial class DayToggle : ObservableObject
{
    public DayToggle(string name) { Name = name; }
    public string Name { get; }
    [ObservableProperty] private bool _on;
}

public sealed partial class EditorViewModel : ObservableObject
{
    private readonly ReminderService _reminders;
    private readonly ISoundPlayer _sound;
    private readonly IClock _clock;
    private readonly ReminderItem _item;
    private readonly bool _isNew;
    private readonly bool _forceEnable;

    public EditorViewModel(ReminderService reminders, ISoundPlayer sound, IClock clock, AppSettings settings, ReminderItem? existing, bool forceEnable = false)
    {
        _reminders = reminders; _sound = sound; _clock = clock; _forceEnable = forceEnable;
        _isNew = existing is null;
        var now = clock.Now;

        if (existing is null)
        {
            // Quick add: the next 15-minute mark.
            var t = now.AddMinutes(15 - now.Minute % 15).AddSeconds(-now.Second);
            _item = new ReminderItem { Time = TimeOnly.FromDateTime(t), SoundId = settings.DefaultSoundId, Repeat = RepeatMode.Daily };
        }
        else _item = existing.Clone();

        Title = _isNew ? "New reminder" : "Edit reminder";
        Message = _item.Message;
        Hour = _item.Time.Hour.ToString("00");
        Minute = _item.Time.Minute.ToString("00");
        Mode = _item.Repeat;
        for (var i = 0; i < 7; i++) Days.Add(new DayToggle(ReminderFormat.DayName(i)) { On = (_item.Days & WeekdaysExtensions.FromIndex(i)) != 0 });
        SelectedSound = _item.SoundId;
        SelectedSnooze = _item.SnoozeMinutes;
        OnceDate = ResolveDate(_item.OnceDate);
    }

    public string Title { get; }
    public string[] SoundOptions { get; } = Sounds.All;
    public int[] SnoozeOptions { get; } = Sounds.SnoozeChoices;
    public ObservableCollection<DayToggle> Days { get; } = new();

    [ObservableProperty] private string _message = "";
    [ObservableProperty] private string _hour = "09";
    [ObservableProperty] private string _minute = "00";
    [ObservableProperty] private RepeatMode _mode;
    [ObservableProperty] private DateTimeOffset? _onceDate;
    [ObservableProperty] private string _selectedSound = Sounds.Chime;
    [ObservableProperty] private int _selectedSnooze = 5;
    [ObservableProperty] private string? _error;

    public bool IsOnce => Mode == RepeatMode.Once;
    public bool IsDaily => Mode == RepeatMode.Daily;
    public bool IsCustom => Mode == RepeatMode.Custom;
    public string DailyText => $"Reminds you every day at {Hour}:{Minute}, weekends included.";

    /// <summary>Raised with true when saved, false when cancelled.</summary>
    public event Action<bool>? CloseRequested;

    partial void OnModeChanged(RepeatMode value)
    {
        OnPropertyChanged(nameof(IsOnce)); OnPropertyChanged(nameof(IsDaily)); OnPropertyChanged(nameof(IsCustom));
        if (value == RepeatMode.Once && OnceDate is null) OnceDate = ResolveDate(null);
    }

    partial void OnHourChanged(string value) => OnPropertyChanged(nameof(DailyText));
    partial void OnMinuteChanged(string value) => OnPropertyChanged(nameof(DailyText));

    /// <summary>Today, or tomorrow when the chosen time has already passed today.</summary>
    private DateTimeOffset ResolveDate(DateOnly? saved)
    {
        if (saved is { } d && !(d.ToDateTime(_item.Time) <= _clock.Now)) return new DateTimeOffset(d.ToDateTime(TimeOnly.MinValue));
        var today = DateOnly.FromDateTime(_clock.Now);
        var date = today.ToDateTime(_item.Time) <= _clock.Now ? today.AddDays(1) : today;
        return new DateTimeOffset(date.ToDateTime(TimeOnly.MinValue));
    }

    private bool TryTime(out TimeOnly time)
    {
        time = default;
        if (!int.TryParse(Hour, out var h) || h is < 0 or > 23) return false;
        if (!int.TryParse(Minute, out var m) || m is < 0 or > 59) return false;
        time = new TimeOnly(h, m);
        return true;
    }

    [RelayCommand]
    private void SelectMode(string mode) => Mode = Enum.Parse<RepeatMode>(mode);

    [RelayCommand]
    private void AddMinutes(int minutes)
    {
        var t = _clock.Now.AddMinutes(minutes);
        Hour = t.Hour.ToString("00"); Minute = t.Minute.ToString("00");
    }

    [RelayCommand]
    private void ToggleDay(DayToggle day) => day.On = !day.On;

    [RelayCommand]
    private void PickDays(string preset)
    {
        for (var i = 0; i < 7; i++)
            Days[i].On = preset switch { "work" => i < 5, "weekend" => i >= 5, _ => true };
    }

    [RelayCommand] private void PreviewSound() => _sound.Play(SelectedSound);

    [RelayCommand]
    private async Task Save()
    {
        Error = null;
        if (!TryTime(out var time)) { Error = "Enter a valid time (hour 00–23, minute 00–59)."; return; }

        var days = Weekdays.None;
        for (var i = 0; i < 7; i++) if (Days[i].On) days |= WeekdaysExtensions.FromIndex(i);

        var item = _item;
        item.Message = Message;
        item.Time = time;
        item.Repeat = Mode;
        item.Days = days;
        item.OnceDate = Mode == RepeatMode.Once && OnceDate is { } d ? DateOnly.FromDateTime(d.DateTime) : null;
        item.SoundId = SelectedSound;
        item.SnoozeMinutes = SelectedSnooze;
        if (_forceEnable) item.Enabled = true;

        if (item.Repeat == RepeatMode.Once && item.Enabled && ReminderSchedule.Next(item, _clock.Now) is null)
        { Error = "That moment has already passed. Pick a later time or date."; return; }

        var result = await _reminders.SaveAsync(item, _isNew);
        if (!result.IsSuccess) { Error = result.Error!.Message; return; }
        _sound.Stop();
        CloseRequested?.Invoke(true);
    }

    [RelayCommand]
    private void Cancel()
    {
        _sound.Stop();
        CloseRequested?.Invoke(false);
    }
}
