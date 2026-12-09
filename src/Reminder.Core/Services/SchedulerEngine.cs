using System.Text.Json;
using Reminder.Core.Interfaces;
using Reminder.Core.Models;
using Reminder.Core.Scheduling;

namespace Reminder.Core.Services;

public sealed class SnoozeEntry
{
    public Guid ReminderId { get; set; }
    public DateTime Until { get; set; }
    /// <summary>The occurrence time the user snoozed (shown in the popup header).</summary>
    public DateTime Occurrence { get; set; }
}

/// <summary>Everything the scheduler must remember across restarts.</summary>
public sealed class SchedulerState
{
    public DateTime? LastChecked { get; set; }
    public List<SnoozeEntry> Snoozes { get; set; } = new();
    public DateTime? PausedUntil { get; set; }
}

public sealed record DueItem(ReminderItem Reminder, DateTime Occurrence, bool Missed);

public sealed class SchedulerStateStore
{
    private const string Key = "scheduler.state";
    private readonly IKeyValueStore _store;
    public SchedulerStateStore(IKeyValueStore store) { _store = store; }

    public SchedulerState Load()
    {
        try
        {
            var json = _store.Get(Key);
            return json is null ? new SchedulerState() : JsonSerializer.Deserialize<SchedulerState>(json) ?? new SchedulerState();
        }
        catch (JsonException) { return new SchedulerState(); }
    }

    public void Save(SchedulerState state) => _store.Set(Key, JsonSerializer.Serialize(state));
}

/// <summary>
/// The scheduling rules with no timers or threads: given the reminders and the current time, what is due now.
/// Catch-up falls out of looking at everything between the last check and now.
/// </summary>
public sealed class SchedulerEngine
{
    public static readonly TimeSpan CatchUpWindow = TimeSpan.FromHours(12);
    public static readonly TimeSpan OnTimeTolerance = TimeSpan.FromMinutes(2);

    public SchedulerEngine(SchedulerState? state = null) { State = state ?? new SchedulerState(); }

    public SchedulerState State { get; }

    public bool IsPaused(DateTime now) => State.PausedUntil is { } p && p > now;

    /// <summary>Returns what is due in (last check, now], then moves the last-check mark to now.</summary>
    public List<DueItem> Poll(IReadOnlyList<ReminderItem> reminders, DateTime now)
    {
        var due = new List<DueItem>();
        // Clock moved backwards: nothing can be due from a time that has not happened yet.
        var from = State.LastChecked is { } l && l <= now ? l : now;
        var earliest = now - CatchUpWindow;
        if (from < earliest) from = earliest;

        var paused = IsPaused(now);
        if (State.PausedUntil is { } pu && pu <= now) State.PausedUntil = null;

        if (!paused)
        {
            foreach (var r in reminders)
            {
                DateTime? latest = null;
                var cursor = from;
                // Bounded: at most one occurrence per day over a 12 h window, so a handful of iterations.
                for (var i = 0; i < 4 && ReminderSchedule.Next(r, cursor) is { } at && at <= now; i++)
                {
                    latest = at;
                    cursor = at;
                }
                if (latest is { } occ) due.Add(new DueItem(r, occ, now - occ > OnTimeTolerance));
            }
        }

        // Snoozes: those that came due fire (also when paused they are dropped, matching "skip, not queue").
        foreach (var s in State.Snoozes.Where(s => s.Until <= now).ToList())
        {
            State.Snoozes.Remove(s);
            if (paused) continue;
            var r = reminders.FirstOrDefault(x => x.Id == s.ReminderId);
            if (r is null) continue;
            if (due.All(d => d.Reminder.Id != r.Id)) due.Add(new DueItem(r, s.Occurrence, now - s.Until > OnTimeTolerance));
        }

        State.LastChecked = now;
        return due.OrderBy(d => d.Occurrence).ThenBy(d => d.Reminder.Message).ToList();
    }

    /// <summary>The next moment something is due: an occurrence or a snooze. Null when nothing is scheduled.</summary>
    public DateTime? NextWake(IReadOnlyList<ReminderItem> reminders, DateTime now)
    {
        DateTime? best = null;
        if (!IsPaused(now) && ReminderSchedule.NextOf(reminders, now) is { } n) best = n.At;
        foreach (var s in State.Snoozes) if (best is null || s.Until < best) best = s.Until;
        if (State.PausedUntil is { } p && p > now && (best is null || best < p)) best = p;
        return best;
    }

    public void Snooze(DueItem item, int minutes, DateTime now) =>
        State.Snoozes.Add(new SnoozeEntry { ReminderId = item.Reminder.Id, Until = now.AddMinutes(minutes), Occurrence = item.Occurrence });

    public void PauseUntil(DateTime until) => State.PausedUntil = until;
    public void Resume() => State.PausedUntil = null;

    /// <summary>Drops snoozes of reminders that were deleted or switched off.</summary>
    public void Prune(IReadOnlyList<ReminderItem> reminders) =>
        State.Snoozes.RemoveAll(s => reminders.All(r => r.Id != s.ReminderId || !r.Enabled));

    public static DateTime TomorrowMorning(DateTime now) => now.Date.AddDays(1).AddHours(8);
}
