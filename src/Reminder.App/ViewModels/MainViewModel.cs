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
    void OpenEditor(ReminderItem? item, bool forceEnable = false);
    void OpenUpdateDialog();
    Task<bool> ConfirmAsync(string title, string message, string confirmLabel);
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
    private readonly DispatcherTimer _tick;
    private List<ReminderItem> _all = new();

    public MainViewModel(ReminderService reminders, IClock clock, IApplicationSettingsService settings, IStartupRegistration startup,
        ISoundPlayer sound, UpdateViewModel update)
    {
        _reminders = reminders; _clock = clock; _settings = settings; _startup = startup; _sound = sound; Update = update;
        _reminders.Changed += (_, _) => Dispatcher.UIThread.Post(() => _ = ReloadAsync());
        _tick = new DispatcherTimer { Interval = TimeSpan.FromSeconds(20) };
        _tick.Tick += (_, _) => RefreshSummary();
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
    [ObservableProperty] private string? _notice;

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
        _all = (await _reminders.ListAsync()).ToList();
        Rebuild();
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
        foreach (var r in q) Rows.Add(new ReminderRowViewModel(r, OnToggleAsync, row => Shell?.OpenEditor(row.Item), DeleteRowAsync));
        IsEmpty = Rows.Count == 0;
        EmptyText = _all.Count == 0 ? "No reminders yet. Press New reminder to add one." : "Nothing matches.";
        RefreshSummary();
    }

    public void RefreshSummary()
    {
        var now = _clock.Now;
        if (ReminderSchedule.NextOf(_all, now) is { } n)
        {
            NextPrefix = "Next: ";
            NextMessage = n.Item.Message;
            NextSuffix = $" at {ReminderFormat.Time(TimeOnly.FromDateTime(n.At))} · {ReminderFormat.RelativeIn(n.At - now)}";
        }
        else
        {
            NextPrefix = ""; NextMessage = ""; NextSuffix = "No upcoming reminders";
        }
        Shell?.RaiseTrayStateChanged();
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
        await _reminders.SetEnabledAsync(row.Item, on);
    }

    [RelayCommand] private void SelectTab(string tab) => Filter = Enum.Parse<ListFilter>(tab);
    [RelayCommand] private void NewReminder() => Shell?.OpenEditor(null);
    private async Task DeleteRowAsync(ReminderRowViewModel row)
    {
        if (Shell is null) return;
        if (await Shell.ConfirmAsync("Delete reminder", $"Delete \"{row.Message}\"? This cannot be undone.", "Delete"))
            await _reminders.DeleteAsync(row.Item.Id);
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
            Notice = r.IsSuccess ? null : r.Error!.Message;
            OnPropertyChanged();
            Shell?.RaiseTrayStateChanged();
        }
    }

    public bool HideToTray
    {
        get => _settings.Current.HideToTrayOnClose;
        set { if (value != _settings.Current.HideToTrayOnClose) { _ = _settings.UpdateAsync(s => s.HideToTrayOnClose = value); OnPropertyChanged(); } }
    }

    public string[] SoundIds { get; } = Sounds.All;
    public string DefaultSound
    {
        get => _settings.Current.DefaultSoundId;
        set { if (value != _settings.Current.DefaultSoundId) { _ = _settings.UpdateAsync(s => s.DefaultSoundId = value); OnPropertyChanged(); _sound.Play(value); } }
    }

    [RelayCommand] private void PreviewDefaultSound() => _sound.Play(DefaultSound);

    public void NotifyStartupChanged() => OnPropertyChanged(nameof(StartWithWindows));
}
