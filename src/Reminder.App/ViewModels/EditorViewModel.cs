using System.Collections.ObjectModel;
using System.Globalization;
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

/// <summary>A row of the Sound list. "Silent" is set apart by a divider and has no preview button.</summary>
public sealed record SoundOption(string Id, string Name)
{
    public bool IsSilent => Id == Sounds.Silent;
    public bool CanPreview => !IsSilent;
    public override string ToString() => Name;
}

public sealed record SnoozeOption(int Minutes, string Label)
{
    public override string ToString() => Label;
}

public sealed partial class EditorViewModel : ObservableObject
{
    private readonly ReminderService _reminders;
    private readonly ISoundPlayer _sound;
    private readonly IClock _clock;
    private readonly ReminderItem _item;
    private readonly bool _isNew;
    private readonly bool _forceEnable;
    private readonly int _volume;

    public EditorViewModel(ReminderService reminders, ISoundPlayer sound, IClock clock, AppSettings settings, ReminderItem? existing, bool forceEnable = false)
    {
        _reminders = reminders; _sound = sound; _clock = clock; _forceEnable = forceEnable; _volume = settings.SoundVolume;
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
        for (var i = 0; i < 7; i++)
        {
            var toggle = new DayToggle(ReminderFormat.DayName(i)) { On = (_item.Days & WeekdaysExtensions.FromIndex(i)) != 0 };
            toggle.PropertyChanged += (_, _) => { DaysError = null; RaiseFirstRing(); };
            Days.Add(toggle);
        }
        SelectedSound = _item.SoundId;
        SelectedSnooze = _item.SnoozeMinutes;
        OnceDate = ResolveDate(_item.OnceDate);
        MessageError = DaysError = DateError = null;
    }

    public string Title { get; }
    public bool IsEditing => !_isNew;
    public string SaveLabel => _isNew ? "Save reminder" : "Save changes";
    public string FirstRingPrefix => _isNew ? "First reminder in " : "Next reminder in ";
    public ReminderItem Item => _item;
    /// <summary>Asks the shell to confirm and delete this reminder (Edit mode only).</summary>
    public event Action<ReminderItem>? DeleteRequested;
    [RelayCommand] private void Delete() => DeleteRequested?.Invoke(_item);
    public SoundOption[] SoundOptions { get; } = Sounds.All.Select(id => new SoundOption(id, Sounds.DisplayName(id))).ToArray();
    public SnoozeOption[] SnoozeOptions { get; } = Sounds.SnoozeChoices.Select(m => new SnoozeOption(m, Sounds.SnoozeLabel(m))).ToArray();
    public ObservableCollection<DayToggle> Days { get; } = new();
    /// <summary>The earliest pickable date.</summary>
    public DateTime Today => _clock.Now.Date;

    [ObservableProperty] private string _message = "";
    [ObservableProperty] private string _hour = "09";
    [ObservableProperty] private string _minute = "00";
    [ObservableProperty] private RepeatMode _mode;
    [ObservableProperty] private DateTime? _onceDate;
    [ObservableProperty] private string _selectedSound = Sounds.Chime;
    [ObservableProperty] private int _selectedSnooze = 5;
    [ObservableProperty] private string? _error;
    [ObservableProperty] private string? _messageError;
    [ObservableProperty] private string? _daysError;
    [ObservableProperty] private string? _dateError;

    public bool HasMessageError => MessageError is not null;
    public bool HasDaysError => DaysError is not null;
    public bool HasDateError => DateError is not null;
    public bool HasError => !string.IsNullOrEmpty(Error);

    public SoundOption SelectedSoundOption
    {
        get => SoundOptions.FirstOrDefault(o => o.Id == SelectedSound) ?? SoundOptions[0];
        set { if (value is not null) SelectedSound = value.Id; }
    }

    public SnoozeOption SelectedSnoozeOption
    {
        get => SnoozeOptions.FirstOrDefault(o => o.Minutes == SelectedSnooze) ?? SnoozeOptions[0];
        set { if (value is not null) SelectedSnooze = value.Minutes; }
    }

    public bool IsOnce => Mode == RepeatMode.Once;
    public bool IsDaily => Mode == RepeatMode.Daily;
    public bool IsCustom => Mode == RepeatMode.Custom;
    public string DailyText => $"Reminds you every day at {Hour}:{Minute}, weekends included.";
    public string DateLabel => OnceDate is { } d ? d.ToString("ddd, MMM d, yyyy", CultureInfo.InvariantCulture) : "Pick a date";

    // "First reminder in ..." box under Repeat: grey with the distance, or red when a Once time is in the past.
    public bool FirstRingVisible => FirstRing.Kind != FirstRingKind.None;
    public bool FirstRingIsError => FirstRing.Kind == FirstRingKind.Passed;
    public bool FirstRingIsInfo => FirstRing.Kind == FirstRingKind.Info;
    public string FirstRingDistance => FirstRing.Distance;
    public string FirstRingWhen => FirstRing.When;

    public enum FirstRingKind { None, Info, Passed }
    public readonly record struct FirstRingState(FirstRingKind Kind, string Distance, string When);

    public FirstRingState FirstRing
    {
        get
        {
            if (!TryTime(out var time)) return new(FirstRingKind.None, "", "");
            var days = PickedDays();
            if (Mode == RepeatMode.Custom && days == Weekdays.None) return new(FirstRingKind.None, "", "");
            var probe = new ReminderItem
            {
                Enabled = true, Time = time, Repeat = Mode, Days = days,
                OnceDate = Mode == RepeatMode.Once && OnceDate is { } d ? DateOnly.FromDateTime(d) : null,
            };
            var now = _clock.Now;
            if (ReminderSchedule.Next(probe, now) is { } at) return new(FirstRingKind.Info, ReminderFormat.Distance(now, at), ReminderFormat.When(now, at));
            return Mode == RepeatMode.Once && OnceDate is not null ? new(FirstRingKind.Passed, "", "") : new(FirstRingKind.None, "", "");
        }
    }

    /// <summary>Raised with true when saved, false when cancelled.</summary>
    public event Action<bool>? CloseRequested;

    private void RaiseFirstRing()
    {
        OnPropertyChanged(nameof(FirstRing)); OnPropertyChanged(nameof(FirstRingVisible)); OnPropertyChanged(nameof(FirstRingIsError));
        OnPropertyChanged(nameof(FirstRingIsInfo)); OnPropertyChanged(nameof(FirstRingDistance)); OnPropertyChanged(nameof(FirstRingWhen));
    }

    partial void OnModeChanged(RepeatMode value)
    {
        OnPropertyChanged(nameof(IsOnce)); OnPropertyChanged(nameof(IsDaily)); OnPropertyChanged(nameof(IsCustom));
        if (value == RepeatMode.Once && OnceDate is null) OnceDate = ResolveDate(null);
        DaysError = null; DateError = null;
        RaiseFirstRing();
    }

    partial void OnMessageChanged(string value) => MessageError = null;
    partial void OnMessageErrorChanged(string? value) => OnPropertyChanged(nameof(HasMessageError));
    partial void OnDaysErrorChanged(string? value) => OnPropertyChanged(nameof(HasDaysError));
    partial void OnDateErrorChanged(string? value) => OnPropertyChanged(nameof(HasDateError));
    partial void OnErrorChanged(string? value) => OnPropertyChanged(nameof(HasError));
    partial void OnSelectedSoundChanged(string value) => OnPropertyChanged(nameof(SelectedSoundOption));
    partial void OnSelectedSnoozeChanged(int value) => OnPropertyChanged(nameof(SelectedSnoozeOption));

    partial void OnHourChanged(string value) { if (Digits(value) is var h && h != value) { Hour = h; return; } OnPropertyChanged(nameof(DailyText)); DateError = null; RaiseFirstRing(); }
    partial void OnMinuteChanged(string value) { if (Digits(value) is var m && m != value) { Minute = m; return; } OnPropertyChanged(nameof(DailyText)); DateError = null; RaiseFirstRing(); }
    partial void OnOnceDateChanged(DateTime? value) { OnPropertyChanged(nameof(DateLabel)); DateError = null; RaiseFirstRing(); }

    /// <summary>Time boxes take digits only (typing and pasting).</summary>
    private static string Digits(string s) => new(s.Where(char.IsAsciiDigit).Take(2).ToArray());

    /// <summary>Today, or tomorrow when the chosen time has already passed today.</summary>
    private DateTime ResolveDate(DateOnly? saved)
    {
        if (saved is { } d && !(d.ToDateTime(_item.Time) <= _clock.Now)) return d.ToDateTime(TimeOnly.MinValue);
        var today = DateOnly.FromDateTime(_clock.Now);
        var date = today.ToDateTime(_item.Time) <= _clock.Now ? today.AddDays(1) : today;
        return date.ToDateTime(TimeOnly.MinValue);
    }

    private bool TryTime(out TimeOnly time)
    {
        time = default;
        if (!int.TryParse(Hour, out var h) || h is < 0 or > 23) return false;
        if (!int.TryParse(Minute, out var m) || m is < 0 or > 59) return false;
        time = new TimeOnly(h, m);
        return true;
    }

    private Weekdays PickedDays()
    {
        var days = Weekdays.None;
        for (var i = 0; i < Days.Count; i++) if (Days[i].On) days |= WeekdaysExtensions.FromIndex(i);
        return days;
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

    [RelayCommand] private void PreviewSound() => _sound.Play(SelectedSound, _volume);
    /// <summary>The ▶ button inside the Sound list: plays without closing the list or changing the selection.</summary>
    [RelayCommand] private void PreviewOption(SoundOption option) => _sound.Play(option.Id, _volume);

    [RelayCommand]
    private async Task Save()
    {
        Error = null; MessageError = null; DaysError = null; DateError = null;
        if (!TryTime(out var time)) { Error = "Enter a valid time (hour 00–23, minute 00–59)."; return; }

        var days = PickedDays();
        var item = _item;
        item.Message = Message;
        item.Time = time;
        item.Repeat = Mode;
        item.Days = days;
        item.OnceDate = Mode == RepeatMode.Once && OnceDate is { } d ? DateOnly.FromDateTime(d) : null;
        item.SoundId = SelectedSound;
        item.SnoozeMinutes = SelectedSnooze;
        if (_forceEnable) item.Enabled = true;

        // Field errors are shown next to their field, all at once.
        if (string.IsNullOrWhiteSpace(item.Message)) MessageError = "Enter a message.";
        if (item.Repeat == RepeatMode.Custom && item.Days == Weekdays.None) DaysError = "Pick at least one day.";
        if (item.Repeat == RepeatMode.Once && item.Enabled && ReminderSchedule.Next(item, _clock.Now) is null)
        {
            var at = (item.OnceDate ?? DateOnly.FromDateTime(_clock.Now)).ToDateTime(item.Time);
            DateError = $"{at.ToString("MMM d", CultureInfo.InvariantCulture)} at {at:HH:mm} has already passed. Pick a later time.";
        }
        if (MessageError is not null || DaysError is not null || DateError is not null) return;

        Reminder.Core.Common.Result result;
        try { result = await _reminders.SaveAsync(item, _isNew); }
        catch (Exception ex) when (ex is not OperationCanceledException)
        { Error = "Couldn’t save your reminders. Try again."; return; }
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
