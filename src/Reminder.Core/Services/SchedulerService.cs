using Microsoft.Extensions.Logging;
using Reminder.Core.Interfaces;
using Reminder.Core.Models;

namespace Reminder.Core.Services;

/// <summary>
/// Drives <see cref="SchedulerEngine"/> with one timer armed for the earliest upcoming moment (at most a minute away, to
/// correct clock drift). Re-polls after sleep, clock changes and edits. <see cref="BatchDue"/> may fire on any thread.
/// </summary>
public sealed class SchedulerService : IDisposable
{
    private static readonly TimeSpan MaxWait = TimeSpan.FromSeconds(60);

    private readonly ReminderService _reminders;
    private readonly SchedulerStateStore _stateStore;
    private readonly IClock _clock;
    private readonly ILogger<SchedulerService> _log;
    private readonly object _gate = new();
    private readonly SchedulerEngine _engine;
    private Timer? _timer;
    private bool _started, _disposed;

    public SchedulerService(ReminderService reminders, SchedulerStateStore stateStore, IClock clock, IPowerEvents power, ILogger<SchedulerService> log)
    {
        _reminders = reminders; _stateStore = stateStore; _clock = clock; _log = log;
        _engine = new SchedulerEngine(stateStore.Load());
        _reminders.Changed += (_, _) => _ = PollAsync();
        power.ResumedOrClockChanged += (_, _) => _ = PollAsync();
    }

    public event Action<IReadOnlyList<DueItem>>? BatchDue;
    public event EventHandler? PauseChanged;
    /// <summary>Raised when a snooze starts, is cancelled, or fires. May fire on any thread.</summary>
    public event EventHandler? SnoozeChanged;

    /// <summary>The reminders that are snoozed right now (copy), with when they fire again.</summary>
    public IReadOnlyList<SnoozeEntry> Snoozes { get { lock (_gate) return _engine.State.Snoozes.Select(s => new SnoozeEntry { ReminderId = s.ReminderId, Until = s.Until, Occurrence = s.Occurrence }).ToList(); } }

    /// <summary>Cancel snooze: the reminder stays on and this one occurrence is dropped.</summary>
    public void CancelSnooze(Guid reminderId)
    {
        lock (_gate) { _engine.State.Snoozes.RemoveAll(s => s.ReminderId == reminderId); _stateStore.Save(_engine.State); }
        SnoozeChanged?.Invoke(this, EventArgs.Empty);
        _ = PollAsync();
    }

    public DateTime? PausedUntil { get { lock (_gate) return _engine.IsPaused(_clock.Now) ? _engine.State.PausedUntil : null; } }

    public async Task StartAsync()
    {
        lock (_gate) { if (_started) return; _started = true; }
        await PollAsync().ConfigureAwait(false);
    }

    public void Snooze(DueItem item, int minutes)
    {
        lock (_gate) { _engine.Snooze(item, minutes, _clock.Now); _stateStore.Save(_engine.State); }
        SnoozeChanged?.Invoke(this, EventArgs.Empty);
        _ = PollAsync();
    }

    public void PauseUntil(DateTime until)
    {
        lock (_gate) { _engine.PauseUntil(until); _stateStore.Save(_engine.State); }
        PauseChanged?.Invoke(this, EventArgs.Empty);
        _ = PollAsync();
    }

    public void PauseFor(TimeSpan span) => PauseUntil(_clock.Now + span);
    public void PauseUntilTomorrowMorning() => PauseUntil(SchedulerEngine.TomorrowMorning(_clock.Now));

    public void Resume()
    {
        lock (_gate) { _engine.Resume(); _stateStore.Save(_engine.State); }
        PauseChanged?.Invoke(this, EventArgs.Empty);
        _ = PollAsync();
    }

    /// <summary>Done on a Once reminder switches it off; repeating reminders simply continue.</summary>
    public async Task CompleteAsync(DueItem item)
    {
        if (item.Reminder.Repeat == RepeatMode.Once) await _reminders.SetEnabledAsync(item.Reminder, false).ConfigureAwait(false);
    }

    private async Task PollAsync()
    {
        try
        {
            var list = await _reminders.ListAsync().ConfigureAwait(false);
            List<DueItem> due;
            bool wasPaused;
            lock (_gate)
            {
                if (_disposed) return;
                var now = _clock.Now;
                wasPaused = _engine.State.PausedUntil is { } p && p <= now;
                _engine.Prune(list);
                due = _engine.Poll(list, now);
                _stateStore.Save(_engine.State);
                Arm(list, now);
            }
            if (wasPaused) PauseChanged?.Invoke(this, EventArgs.Empty);
            if (due.Count > 0) SnoozeChanged?.Invoke(this, EventArgs.Empty);
            if (due.Count > 0)
            {
                _log.LogInformation("{Count} reminder(s) due", due.Count);
                BatchDue?.Invoke(due);
            }
        }
        catch (Exception ex)
        {
            _log.LogError(ex, "Scheduler poll failed");
            lock (_gate) { if (!_disposed) _timer?.Change(MaxWait, Timeout.InfiniteTimeSpan); }
        }
    }

    private void Arm(IReadOnlyList<ReminderItem> list, DateTime now)
    {
        var wake = _engine.NextWake(list, now);
        var wait = wake is { } w ? w - now : MaxWait;
        if (wait > MaxWait) wait = MaxWait;
        if (wait < TimeSpan.FromMilliseconds(200)) wait = TimeSpan.FromMilliseconds(200);
        // Wake slightly after the moment so the poll sees it as due.
        wait += TimeSpan.FromMilliseconds(50);
        if (_timer is null) _timer = new Timer(_ => _ = PollAsync(), null, wait, Timeout.InfiniteTimeSpan);
        else _timer.Change(wait, Timeout.InfiniteTimeSpan);
    }

    public void Dispose()
    {
        lock (_gate) { _disposed = true; _timer?.Dispose(); }
    }
}
