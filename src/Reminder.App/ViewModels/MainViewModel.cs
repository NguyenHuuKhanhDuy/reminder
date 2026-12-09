using System.Collections.ObjectModel;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Reminder.Core.Interfaces;
using Reminder.Core.Models;
using Reminder.Core.Scheduling;
using Reminder.Core.Services;

namespace Reminder.App.ViewModels;

public enum ListFilter { All, Today, Off }

public interface IAppShell
{
    void ShowMain();
    void OpenEditor(ReminderItem? item, bool forceEnable = false, ReminderItem? prefill = null);
    void OpenQuickAdd();
    void OpenUpdateDialog();
    Task<bool> ConfirmAsync(string title, string name, string detail, string confirmLabel);
    void Exit();
    /// <summary>Tells the tray that something it shows changed (startup toggle, pause, update).</summary>
    event EventHandler? TrayStateChanged;
    void RaiseTrayStateChanged();
}

public sealed partial class MainViewModel : ObservableObject
{
    private readonly ReminderService _reminders;
    private readonly IClock _clock;
    private readonly IApplicationSettingsService _settings;
    private readonly IStartupRegistration _startup;
    private readonly ISoundPlayer _sound;
    private readonly SchedulerService _scheduler;
    private readonly DispatcherTimer _tick;
    private Func<Task>? _retry;
    private List<ReminderItem> _all = new();

    public MainViewModel(ReminderService reminders, IClock clock, IApplicationSettingsService settings, IStartupRegistration startup,
        ISoundPlayer sound, UpdateViewModel update, SchedulerService scheduler)
    {
        _reminders = reminders; _clock = clock; _settings = settings; _startup = startup; _sound = sound; Update = update; _scheduler = scheduler;
        _scheduler.PauseChanged += (_, _) => Dispatcher.UIThread.Post(RefreshSummary);
        _scheduler.SnoozeChanged += (_, _) => Dispatcher.UIThread.Post(() => Rebuild());
        _reminders.Changed += (_, _) => Dispatcher.UIThread.Post(() => _ = ReloadAsync());
        _tick = new DispatcherTimer { Interval = TimeSpan.FromSeconds(20) };
        _tick.Tick += (_, _) => { if (Rows.Any(r => r.IsSnoozed)) Rebuild(); else RefreshSummary(); };
        _tick.Start();
    }

    public IAppShell? Shell { get; set; }
    public UpdateViewModel Update { get; }

    public ObservableCollection<ReminderRowViewModel> Rows { get; } = new();

    [ObservableProperty] private string _searchText = "";
    [ObservableProperty] private ListFilter _filter = ListFilter.All;
    [ObservableProperty] private string _allLabel = "All 0";
    [ObservableProperty] private string _todayLabel = "Today 0";
    [ObservableProperty] private string _offLabel = "Off 0";
    [ObservableProperty] private string _nextPrefix = "";
    [ObservableProperty] private string _nextMessage = "";
    [ObservableProperty] private string _nextSuffix = "No upcoming reminders";
    [ObservableProperty] private bool _isEmpty;
    [ObservableProperty] private string _emptyText = "";
    [ObservableProperty] private string? _bannerError;
    [ObservableProperty] private bool _isPaused;
    [ObservableProperty] private string _pausedText = "";
    [ObservableProperty] private bool _hasNoReminders;
    [ObservableProperty] private bool _noResults;
    [ObservableProperty] private bool _hasRows;
    [ObservableProperty] private string _noResultsText = "";
    public bool HasBannerError => BannerError is not null;
    public bool HasReminders => !HasNoReminders;
    partial void OnBannerErrorChanged(string? value) => OnPropertyChanged(nameof(HasBannerError));
    partial void OnHasNoRemindersChanged(bool value) => OnPropertyChanged(nameof(HasReminders));

    public bool IsAllTab => Filter == ListFilter.All;
    public bool IsTodayTab => Filter == ListFilter.Today;
    public bool IsOffTab => Filter == ListFilter.Off;

    partial void OnSearchTextChanged(string value) => Rebuild();
    partial void OnFilterChanged(ListFilter value)
    {
        OnPropertyChanged(nameof(IsAllTab)); OnPropertyChanged(nameof(IsTodayTab)); OnPropertyChanged(nameof(IsOffTab));
        Rebuild();
    }

    public async Task ReloadAsync()
    {
        try
        {
            _all = (await _reminders.ListAsync()).ToList();
            Rebuild();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Serilog.Log.Error(ex, "Reloading the list failed");
            Fail("Couldn’t load your reminders.", ReloadAsync);
        }
    }

    private void Rebuild()
    {
        var now = _clock.Now;
        AllLabel = $"All {_all.Count}";
        TodayLabel = $"Today {_all.Count(r => ReminderSchedule.OccursToday(r, now))}";
        OffLabel = $"Off {_all.Count(r => !r.Enabled)}";

        IEnumerable<ReminderItem> q = Filter switch
        {
            ListFilter.Today => _all.Where(r => ReminderSchedule.OccursToday(r, now)),
            ListFilter.Off => _all.Where(r => !r.Enabled),
            _ => _all,
        };
        var term = SearchText.Trim();
        if (term.Length > 0) q = q.Where(r => r.Message.Contains(term, StringComparison.CurrentCultureIgnoreCase));

        Rows.Clear();
        var snoozes = _scheduler.Snoozes.ToDictionary(s => s.ReminderId);
        // Snoozed reminders move to the top.
        foreach (var r in q.OrderBy(r => snoozes.ContainsKey(r.Id) ? 0 : 1))
            Rows.Add(new ReminderRowViewModel(r, OnToggleAsync, row => Shell?.OpenEditor(row.Item), DeleteRowAsync, DuplicateRowAsync,
                snoozes.GetValueOrDefault(r.Id), now, row => _scheduler.CancelSnooze(row.Item.Id)));
        IsEmpty = Rows.Count == 0 && _all.Count > 0 && term.Length == 0;
        HasRows = Rows.Count > 0;
        HasNoReminders = _all.Count == 0;
        NoResults = term.Length > 0 && Rows.Count == 0;
        NoResultsText = $"No reminders match “{term}”";
        EmptyText = Filter == ListFilter.Off ? "Nothing is turned off." : "Nothing scheduled for today.";
        RefreshSummary();
    }

    public void RefreshSummary()
    {
        var now = _clock.Now;
        if (_scheduler.PausedUntil is { } until)
        {
            IsPaused = true;
            PausedText = $"Paused until {ReminderFormat.When(now, until)}";
            NextPrefix = ""; NextMessage = ""; NextSuffix = "";
        }
        else
        {
            IsPaused = false;
            if (ReminderSchedule.NextOf(_all, now) is { } n)
            {
                NextPrefix = "Next: ";
                NextMessage = n.Item.Message;
                NextSuffix = n.At.Date == now.Date
                    ? $" at {ReminderFormat.Time(TimeOnly.FromDateTime(n.At))} · {ReminderFormat.RelativeIn(n.At - now)}"
                    : $" · {ReminderFormat.When(now, n.At)}";
            }
            else
            {
                NextPrefix = ""; NextMessage = "";
                NextSuffix = _all.Count == 0 ? "No upcoming reminders" : _all.All(r => !r.Enabled) ? "No upcoming reminders · all are turned off" : "No upcoming reminders";
            }
        }
        Shell?.RaiseTrayStateChanged();
    }

    [RelayCommand] private void ResumeNow() => _scheduler.Resume();
    [RelayCommand] private void ClearSearch() => SearchText = "";
    [RelayCommand] private void DismissBanner() { BannerError = null; _retry = null; }
    [RelayCommand]
    private async Task RetryBanner()
    {
        var retry = _retry;
        BannerError = null; _retry = null;
        if (retry is not null) await retry();
    }

    private void Fail(string text, Func<Task> retry) { BannerError = text; _retry = retry; }

    private async Task Guard(Func<Task> action)
    {
        try { await action(); }
        catch (Exception ex) when (ex is not OperationCanceledException)
        { Fail("Couldn’t save your reminders. Check that the disk isn’t full or read-only.", () => Guard(action)); }
    }

    /// <summary>For the tray menu.</summary>
    public (string Time, string Message)? NextForTray() =>
        ReminderSchedule.NextOf(_all, _clock.Now) is { } n ? (ReminderFormat.Time(TimeOnly.FromDateTime(n.At)), n.Item.Message) : null;

    private async Task OnToggleAsync(ReminderRowViewModel row, bool on)
    {
        // Switching on a Once reminder whose moment has passed needs a new date first.
        if (on && row.Item.Repeat == RepeatMode.Once && ReminderSchedule.Next(new ReminderItem
            { Time = row.Item.Time, Repeat = RepeatMode.Once, OnceDate = row.Item.OnceDate, Enabled = true }, _clock.Now) is null)
        {
            row.SetSilently(false);
            Shell?.OpenEditor(row.Item, forceEnable: true);
            return;
        }
        await Guard(() => _reminders.SetEnabledAsync(row.Item, on));
    }

    [RelayCommand] private void SelectTab(string tab) => Filter = Enum.Parse<ListFilter>(tab);
    [RelayCommand] private void NewReminder() => Shell?.OpenEditor(null);
    private async Task DeleteRowAsync(ReminderRowViewModel row)
    {
        if (Shell is null) return;
        var detail = $"{row.Time} · {ReminderFormat.RepeatSummary(row.Item)}";
        if (await Shell.ConfirmAsync("Delete this reminder?", row.Message, detail, "Delete"))
            await Guard(() => _reminders.DeleteAsync(row.Item.Id));
    }

    private async Task DuplicateRowAsync(ReminderRowViewModel row)
    {
        var r = await _reminders.DuplicateAsync(row.Item);
        if (!r.IsSuccess) Fail(r.Error!.Message, () => DuplicateRowAsync(row));
    }

    // Footer
    public bool IsStartupSupported => _startup.IsSupported;
    public string StartupHint => _startup.IsSupported ? "" : "Available in the installed version";

    public bool StartWithWindows
    {
        get => _startup.IsEnabled;
        set
        {
            if (value == _startup.IsEnabled) return;
            var r = _startup.Set(value);
            BannerError = r.IsSuccess ? null : r.Error!.Message;
            OnPropertyChanged();
            Shell?.RaiseTrayStateChanged();
        }
    }

    public bool HideToTray
    {
        get => _settings.Current.HideToTrayOnClose;
        set { if (value != _settings.Current.HideToTrayOnClose) { _ = _settings.UpdateAsync(s => s.HideToTrayOnClose = value); OnPropertyChanged(); } }
    }

    // Sound settings panel
    public SoundOption[] SoundOptions { get; } = Sounds.All.Select(id => new SoundOption(id, Sounds.DisplayName(id))).ToArray();
    public SoundOption DefaultSoundOption
    {
        get => SoundOptions.FirstOrDefault(o => o.Id == _settings.Current.DefaultSoundId) ?? SoundOptions[0];
        set { if (value is not null && value.Id != _settings.Current.DefaultSoundId) { _ = _settings.UpdateAsync(s => s.DefaultSoundId = value.Id); OnPropertyChanged(); } }
    }

    public double Volume
    {
        get => _settings.Current.SoundVolume;
        set
        {
            var v = (int)Math.Round(Math.Clamp(value, 0, 100));
            if (v == _settings.Current.SoundVolume) return;
            _ = _settings.UpdateAsync(s => s.SoundVolume = v);
            OnPropertyChanged(); OnPropertyChanged(nameof(VolumeLabel));
        }
    }
    public string VolumeLabel => $"{_settings.Current.SoundVolume}%";

    public bool RepeatSound
    {
        get => _settings.Current.RepeatSoundUntilDismissed;
        set { if (value != _settings.Current.RepeatSoundUntilDismissed) { _ = _settings.UpdateAsync(s => s.RepeatSoundUntilDismissed = value); OnPropertyChanged(); } }
    }

    public bool SilentWhenDnd
    {
        get => _settings.Current.SilentWhenDoNotDisturb;
        set { if (value != _settings.Current.SilentWhenDoNotDisturb) { _ = _settings.UpdateAsync(s => s.SilentWhenDoNotDisturb = value); OnPropertyChanged(); } }
    }

    [RelayCommand] private void PreviewDefaultSound() => _sound.Play(_settings.Current.DefaultSoundId, _settings.Current.SoundVolume);
    [RelayCommand] private void PreviewOption(SoundOption option) => _sound.Play(option.Id, _settings.Current.SoundVolume);

    public void NotifyStartupChanged() => OnPropertyChanged(nameof(StartWithWindows));
}
