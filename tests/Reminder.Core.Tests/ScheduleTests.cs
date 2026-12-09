using Reminder.Core.Models;
using Reminder.Core.Scheduling;

namespace Reminder.Core.Tests;

public class ScheduleTests
{
    private static ReminderItem R(string time, RepeatMode mode, Weekdays days = Weekdays.None, DateOnly? once = null, bool enabled = true) =>
        new() { Message = "x", Time = TimeOnly.Parse(time), Repeat = mode, Days = days, OnceDate = once, Enabled = enabled };

    // 2026-12-09 is a Wednesday, 2026-12-11 a Friday.
    private static DateTime D(int day, string time) => new DateTime(2026, 12, day).Add(TimeSpan.Parse(time));

    [Theory]
    [InlineData(9, "14:14", 9, "15:00", "First reminder in 46 min · today at 15:00")]
    [InlineData(9, "16:00", 10, "15:00", "First reminder in 23 h · tomorrow at 15:00")]
    [InlineData(9, "15:00", 12, "15:00", "First reminder in 3 days · Sat, Dec 12 at 15:00")]
    [InlineData(9, "14:00", 9, "14:00:30", "First reminder in less than a minute · today at 14:00")]
    [InlineData(9, "09:00", 9, "14:10", "First reminder in 5 h 10 min · today at 14:10")]
    [InlineData(9, "09:00", 10, "14:00", "First reminder in 1 day · tomorrow at 14:00")]
    public void FirstRing_text(int nowDay, string nowTime, int atDay, string atTime, string expected) =>
        Assert.Equal(expected, ReminderFormat.FirstRing(D(nowDay, nowTime), D(atDay, atTime)));

    [Fact]
    public void Daily_today_later() => Assert.Equal(D(9, "15:30"), ReminderSchedule.Next(R("15:30", RepeatMode.Daily), D(9, "14:00")));

    [Fact]
    public void Daily_passed_goes_to_tomorrow() => Assert.Equal(D(10, "09:00"), ReminderSchedule.Next(R("09:00", RepeatMode.Daily), D(9, "09:00")));

    [Fact]
    public void Custom_friday_after_time_rolls_to_monday() =>
        Assert.Equal(D(14, "09:00"), ReminderSchedule.Next(R("09:00", RepeatMode.Custom, Weekdays.Work), D(11, "10:00")));

    [Fact]
    public void Custom_weekend_only_from_wednesday() =>
        Assert.Equal(D(12, "10:00"), ReminderSchedule.Next(R("10:00", RepeatMode.Custom, Weekdays.Weekend), D(9, "08:00")));

    [Fact]
    public void Custom_single_day_next_week() =>
        Assert.Equal(D(16, "10:00"), ReminderSchedule.Next(R("10:00", RepeatMode.Custom, Weekdays.Wed), D(9, "10:00")));

    [Fact]
    public void Custom_no_days_has_no_occurrence() => Assert.Null(ReminderSchedule.Next(R("10:00", RepeatMode.Custom), D(9, "08:00")));

    [Fact]
    public void Once_future_and_past()
    {
        var r = R("14:00", RepeatMode.Once, once: new DateOnly(2026, 12, 15));
        Assert.Equal(D(15, "14:00"), ReminderSchedule.Next(r, D(9, "08:00")));
        Assert.Null(ReminderSchedule.Next(r, D(15, "14:00")));
    }

    [Fact]
    public void Disabled_has_no_occurrence() => Assert.Null(ReminderSchedule.Next(R("15:30", RepeatMode.Daily, enabled: false), D(9, "14:00")));

    [Fact]
    public void Dst_spring_forward_keeps_wall_clock_time()
    {
        // Wall-clock math on unspecified DateTime: 09:00 stays 09:00 on the day clocks change.
        var r = R("09:00", RepeatMode.Daily);
        Assert.Equal(new DateTime(2026, 3, 29, 9, 0, 0), ReminderSchedule.Next(r, new DateTime(2026, 3, 28, 10, 0, 0)));
    }

    [Fact]
    public void NextOf_picks_the_soonest()
    {
        var a = R("17:00", RepeatMode.Daily); var b = R("15:30", RepeatMode.Daily);
        Assert.Same(b, ReminderSchedule.NextOf([a, b], D(9, "14:00"))!.Value.Item);
    }

    [Fact]
    public void OccursToday_includes_passed_times()
    {
        Assert.True(ReminderSchedule.OccursToday(R("09:00", RepeatMode.Daily), D(9, "14:00")));
        Assert.False(ReminderSchedule.OccursToday(R("09:00", RepeatMode.Custom, Weekdays.Fri), D(9, "14:00")));
    }

    [Fact]
    public void Validation()
    {
        Assert.False(ReminderSchedule.Validate(new ReminderItem { Message = "  " }).IsSuccess);
        Assert.False(ReminderSchedule.Validate(new ReminderItem { Message = "a", Repeat = RepeatMode.Custom, Days = Weekdays.None }).IsSuccess);
        Assert.False(ReminderSchedule.Validate(new ReminderItem { Message = "a", Repeat = RepeatMode.Once }).IsSuccess);
        Assert.True(ReminderSchedule.Validate(new ReminderItem { Message = "a" }).IsSuccess);
    }

    [Fact]
    public void Format_helpers()
    {
        Assert.Equal("in 1 h 30 min", ReminderFormat.RelativeIn(TimeSpan.FromMinutes(90)));
        Assert.Equal("in 45 min", ReminderFormat.RelativeIn(TimeSpan.FromMinutes(45)));
        Assert.Equal("Repeats Mon – Fri", ReminderFormat.RepeatSummary(R("9:00", RepeatMode.Custom, Weekdays.Work)));
        Assert.Equal("Repeats Mon, Wed", ReminderFormat.RepeatSummary(R("9:00", RepeatMode.Custom, Weekdays.Mon | Weekdays.Wed)));
        Assert.Equal("Once · Dec 15, 2026", ReminderFormat.RowLabel(R("9:00", RepeatMode.Once, once: new DateOnly(2026, 12, 15))));
        Assert.Equal("15:30 · WEDNESDAY, DEC 9", ReminderFormat.PopupHeader(D(9, "15:30")));
    }
}
