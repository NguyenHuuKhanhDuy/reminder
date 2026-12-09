using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Reminder.Core.Interfaces;
using Reminder.Core.Models;
using Reminder.Core.Scheduling;
using Reminder.Core.Services;

namespace Reminder.App.ViewModels;

public enum QuickPreset { None, In15, In1Hour, Tomorrow }

/// <summary>Ctrl+Alt+R: message and time on one line, a few quick times, Enter to save. Always creates a "Once" reminder.</summary>
public sealed partial class QuickAddViewModel : ObservableObject
{
    private readonly ReminderService _reminders;
    private readonly IClock _clock;
    private readonly AppSettings _settings;
    private bool _syncing;

    public QuickAddViewModel(ReminderService reminders, IClock clock, AppSettings settings)
    {
        _reminders = reminders; _clock = clock; _settings = settings;
        Choose(QuickPreset.In1Hour);
    }

    [ObservableProperty] private string _message = "";
    [ObservableProperty] private string _timeText = "";
    [ObservableProperty] private QuickPreset _preset;
    [ObservableProperty] private string? _error;

    /// <summary>The moment the reminder will ring, or null while the time box holds something unreadable.</summary>
    public DateTime? At { get; private set; }

    public bool IsIn15 => Preset == QuickPreset.In15;
    public bool IsIn1Hour => Preset == QuickPreset.In1Hour;
    public bool IsTomorrow => Preset == QuickPreset.Tomorrow;
    public bool HasError => Error is not null;

    public string Summary
    {
        get
        {
            if (At is not { } at) return "Enter a time like 16:30";
            var now = _clock.Now;
            return $"Once · {ReminderFormat.When(now, at)} · in {ReminderFormat.Distance(now, at)}";
        }
    }

    /// <summary>Raised with true when saved, false when cancelled or handed over to the full editor.</summary>
    public event Action<bool>? CloseRequested;
    /// <summary>"More options": open the full editor with what has been typed so far.</summary>
    public event Action<ReminderItem>? MoreOptionsRequested;
    public event Action? FocusTimeRequested;

    partial void OnPresetChanged(QuickPreset value)
    {
        OnPropertyChanged(nameof(IsIn15)); OnPropertyChanged(nameof(IsIn1Hour)); OnPropertyChanged(nameof(IsTomorrow));
    }

    partial void OnMessageChanged(string value) => Error = null;
    partial void OnErrorChanged(string? value) => OnPropertyChanged(nameof(HasError));

    partial void OnTimeTextChanged(string value)
    {
        if (_syncing) return;
        // Typing a time overrides any preset; the date is today, or tomorrow when that time has already passed.
        Preset = QuickPreset.None;
        At = TryParse(value, out var t) ? Resolve(t) : null;
        OnPropertyChanged(nameof(At)); OnPropertyChanged(nameof(Summary));
    }

    private DateTime Resolve(TimeOnly t)
    {
        var now = _clock.Now;
        var at = DateOnly.FromDateTime(now).ToDateTime(t);
        return at <= now ? at.AddDays(1) : at;
    }

    private static bool TryParse(string s, out TimeOnly t) =>
        TimeOnly.TryParseExact(s.Trim(), ["H:mm", "HH:mm"], CultureInfo.InvariantCulture, DateTimeStyles.None, out t);

    private void SetAt(DateTime at, QuickPreset preset)
    {
        _syncing = true;
        At = at;
        TimeText = at.ToString("HH:mm", CultureInfo.InvariantCulture);
        Preset = preset;
        _syncing = false;
        OnPropertyChanged(nameof(At)); OnPropertyChanged(nameof(Summary));
    }

    private DateTime NowToMinute()
    {
        var n = _clock.Now;
        return new DateTime(n.Year, n.Month, n.Day, n.Hour, n.Minute, 0);
    }

    [RelayCommand]
    private void Choose(QuickPreset preset)
    {
        var now = NowToMinute();
        switch (preset)
        {
            case QuickPreset.In15: SetAt(now.AddMinutes(15), preset); break;
            case QuickPreset.In1Hour: SetAt(now.AddHours(1), preset); break;
            case QuickPreset.Tomorrow: SetAt(now.Date.AddDays(1).AddHours(9), preset); break;
        }
    }

    [RelayCommand] private void PickTime() => FocusTimeRequested?.Invoke();

    private ReminderItem Build() => new()
    {
        Message = Message.Trim(),
        Repeat = RepeatMode.Once,
        Time = TimeOnly.FromDateTime(At ?? _clock.Now),
        OnceDate = DateOnly.FromDateTime(At ?? _clock.Now),
        SoundId = _settings.DefaultSoundId,
        SnoozeMinutes = 5,
        Enabled = true,
    };

    [RelayCommand]
    private async Task Save()
    {
        if (string.IsNullOrWhiteSpace(Message)) { Error = "Enter a message."; return; }
        if (At is null) { Error = "Enter a time like 16:30."; return; }
        Reminder.Core.Common.Result result;
        try { result = await _reminders.SaveAsync(Build(), isNew: true); }
        catch (Exception) { Error = "Couldn’t save your reminders. Try again."; return; }
        if (!result.IsSuccess) { Error = result.Error!.Message; return; }
        CloseRequested?.Invoke(true);
    }

    [RelayCommand]
    private void MoreOptions()
    {
        var item = Build();
        CloseRequested?.Invoke(false);
        MoreOptionsRequested?.Invoke(item);
    }

    [RelayCommand] private void Cancel() => CloseRequested?.Invoke(false);
}
