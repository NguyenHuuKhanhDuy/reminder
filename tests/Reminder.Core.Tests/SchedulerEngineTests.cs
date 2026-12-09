using Reminder.Core.Models;
using Reminder.Core.Services;

namespace Reminder.Core.Tests;

public class SchedulerEngineTests
{
    private static ReminderItem R(string msg, string time, RepeatMode mode = RepeatMode.Daily, Weekdays days = Weekdays.All, DateOnly? once = null) =>
        new() { Message = msg, Time = TimeOnly.Parse(time), Repeat = mode, Days = days, OnceDate = once };

    private static DateTime T(int day, string time) => new DateTime(2026, 12, day).Add(TimeSpan.Parse(time));

    private static SchedulerEngine Started(DateTime at) => new(new SchedulerState { LastChecked = at });

    [Fact]
    public void Fires_when_time_is_reached_and_only_once()
    {
        var e = Started(T(9, "15:29:59"));
        var r = new[] { R("water", "15:30") };
        var due = e.Poll(r, T(9, "15:30:01"));
        Assert.Single(due);
        Assert.False(due[0].Missed);
        Assert.Empty(e.Poll(r, T(9, "15:30:02")));
        Assert.Empty(e.Poll(r, T(9, "15:31:00")));
    }

    [Fact]
    public void Nothing_before_the_time() => Assert.Empty(Started(T(9, "15:00")).Poll([R("w", "15:30")], T(9, "15:29")));

    [Fact]
    public void Wake_from_sleep_shows_a_missed_popup()
    {
        var e = Started(T(9, "15:00"));
        var due = e.Poll([R("w", "15:30")], T(9, "16:10"));
        Assert.Single(due);
        Assert.True(due[0].Missed);
    }

    [Fact]
    public void Old_misses_are_skipped_and_only_the_latest_recent_one_shows()
    {
        var e = Started(T(6, "09:00")); // app was off for 3 days
        var due = e.Poll([R("standup", "09:00")], T(9, "10:00"));
        Assert.Single(due); // 09:00 today is within 12 h; older days are ignored
        Assert.Equal(T(9, "09:00"), due[0].Occurrence);

        var e2 = Started(T(6, "09:00"));
        Assert.Empty(e2.Poll([R("standup", "09:00")], T(9, "23:00"))); // 14 h ago: too old
    }

    [Fact]
    public void Same_time_reminders_come_in_one_poll()
    {
        var e = Started(T(9, "08:59"));
        var due = e.Poll([R("standup", "09:00"), R("email", "09:00")], T(9, "09:00:01"));
        Assert.Equal(2, due.Count);
    }

    [Fact]
    public void Snooze_refires_later_and_survives_a_restart()
    {
        var item = R("w", "15:30");
        var e = Started(T(9, "15:29"));
        var due = e.Poll([item], T(9, "15:30:01"));
        e.Snooze(due[0], 10, T(9, "15:30:05"));

        // "Restart": a new engine over the same persisted state.
        var json = System.Text.Json.JsonSerializer.Serialize(e.State);
        var e2 = new SchedulerEngine(System.Text.Json.JsonSerializer.Deserialize<SchedulerState>(json));
        Assert.Empty(e2.Poll([item], T(9, "15:35")));
        var again = e2.Poll([item], T(9, "15:40:06"));
        Assert.Single(again);
        Assert.Empty(e2.Poll([item], T(9, "15:41")));
    }

    [Fact]
    public void Pause_skips_instead_of_queueing_and_expires()
    {
        var e = Started(T(9, "14:00"));
        e.PauseUntil(T(9, "15:00"));
        var item = R("w", "14:30");
        Assert.Empty(e.Poll([item], T(9, "14:30:01")));
        Assert.True(e.IsPaused(T(9, "14:45")));
        Assert.Empty(e.Poll([item], T(9, "15:00:01"))); // the 14:30 occurrence is not replayed
        Assert.False(e.IsPaused(T(9, "15:00:01")));
        Assert.Single(e.Poll([item], T(10, "14:30:01")));
    }

    [Fact]
    public void Snooze_due_during_pause_is_dropped()
    {
        var item = R("w", "14:30");
        var e = Started(T(9, "14:29"));
        var due = e.Poll([item], T(9, "14:30:01"));
        e.Snooze(due[0], 5, T(9, "14:30:02"));
        e.PauseUntil(T(9, "16:00"));
        Assert.Empty(e.Poll([item], T(9, "14:36")));
        Assert.Empty(e.State.Snoozes);
    }

    [Fact]
    public void Clock_moved_backwards_does_not_fire_future_things()
    {
        var e = Started(T(9, "16:00"));
        Assert.Empty(e.Poll([R("w", "15:30")], T(9, "15:00")));
    }

    [Fact]
    public void Prune_removes_snoozes_of_deleted_reminders()
    {
        var item = R("w", "15:30");
        var e = Started(T(9, "15:29"));
        var due = e.Poll([item], T(9, "15:30:01"));
        e.Snooze(due[0], 5, T(9, "15:30:02"));
        e.Prune([]);
        Assert.Empty(e.State.Snoozes);
    }

    [Fact]
    public void NextWake_is_the_earlier_of_occurrence_and_snooze()
    {
        var item = R("w", "17:00");
        var e = Started(T(9, "14:00"));
        e.State.Snoozes.Add(new SnoozeEntry { ReminderId = item.Id, Until = T(9, "15:00"), Occurrence = T(9, "14:50") });
        Assert.Equal(T(9, "15:00"), e.NextWake([item], T(9, "14:00")));
    }

    [Fact]
    public void Tomorrow_morning_is_eight()
    {
        Assert.Equal(T(10, "08:00"), SchedulerEngine.TomorrowMorning(T(9, "23:50")));
        Assert.Equal(T(10, "08:00"), SchedulerEngine.TomorrowMorning(T(9, "06:00")));
    }

    [Fact]
    public void Once_reminder_fires_once()
    {
        var item = R("call", "14:00", RepeatMode.Once, once: new DateOnly(2026, 12, 9));
        var e = Started(T(9, "13:59"));
        Assert.Single(e.Poll([item], T(9, "14:00:01")));
        Assert.Empty(e.Poll([item], T(9, "14:05")));
        Assert.Empty(e.Poll([item], T(10, "14:00:01")));
    }
}
