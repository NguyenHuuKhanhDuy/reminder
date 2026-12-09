using Reminder.Core.Common;
using Reminder.Core.Models;

namespace Reminder.Core.Scheduling;

public static class ReminderSchedule
{
    /// <summary>Next occurrence strictly after <paramref name="after"/> in local wall-clock time, or null.</summary>
    public static DateTime? Next(ReminderItem r, DateTime after)
    {
        if (!r.Enabled) return null;
        var t = r.Time.ToTimeSpan();
        switch (r.Repeat)
        {
            case RepeatMode.Once:
                if (r.OnceDate is not { } d) return null;
                var at = d.ToDateTime(r.Time);
                return at > after ? at : null;
            case RepeatMode.Daily:
                return FirstMatch(after, t, _ => true);
            default:
                if (r.Days == Weekdays.None) return null;
                return FirstMatch(after, t, day => (r.Days & WeekdaysExtensions.From(day)) != 0);
        }
    }

    private static DateTime? FirstMatch(DateTime after, TimeSpan t, Func<DayOfWeek, bool> allowed)
    {
        var date = after.Date;
        for (var i = 0; i <= 8; i++)
        {
            var c = date.AddDays(i) + t;
            if (c > after && allowed(c.DayOfWeek)) return c;
        }
        return null;
    }

    /// <summary>The soonest upcoming enabled reminder.</summary>
    public static (ReminderItem Item, DateTime At)? NextOf(IEnumerable<ReminderItem> items, DateTime after)
    {
        (ReminderItem, DateTime)? best = null;
        foreach (var r in items)
            if (Next(r, after) is { } at && (best is null || at < best.Value.Item2)) best = (r, at);
        return best;
    }

    /// <summary>True when the reminder is enabled and occurs today (the occurrence may already have passed).</summary>
    public static bool OccursToday(ReminderItem r, DateTime now) =>
        Next(r, now.Date.AddTicks(-1)) is { } at && at.Date == now.Date;

    public static Result Validate(ReminderItem r)
    {
        if (string.IsNullOrWhiteSpace(r.Message)) return Result.Fail(ErrorCode.Validation, "Enter a message.");
        if (r.Message.Length > ReminderItem.MaxMessageLength) return Result.Fail(ErrorCode.Validation, $"The message can have at most {ReminderItem.MaxMessageLength} characters.");
        if (r.Repeat == RepeatMode.Custom && r.Days == Weekdays.None) return Result.Fail(ErrorCode.Validation, "Pick at least one day.");
        if (r.Repeat == RepeatMode.Once && r.OnceDate is null) return Result.Fail(ErrorCode.Validation, "Pick a date.");
        return Result.Ok();
    }
}
