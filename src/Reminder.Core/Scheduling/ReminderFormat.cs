using System.Globalization;
using Reminder.Core.Models;

namespace Reminder.Core.Scheduling;

public static class ReminderFormat
{
    private static readonly string[] DayNames = ["Mon", "Tue", "Wed", "Thu", "Fri", "Sat", "Sun"];

    public static string Time(TimeOnly t) => t.ToString("HH:mm", CultureInfo.InvariantCulture);

    public static string RelativeIn(TimeSpan span)
    {
        if (span < TimeSpan.FromMinutes(1)) return "in less than a minute";
        var days = (int)span.TotalDays;
        var hours = span.Hours;
        var mins = span.Minutes;
        if (days >= 1) return hours > 0 ? $"in {days} d {hours} h" : $"in {days} d";
        if (span.TotalHours >= 1) return mins > 0 ? $"in {(int)span.TotalHours} h {mins} min" : $"in {(int)span.TotalHours} h";
        return $"in {(int)span.TotalMinutes} min";
    }

    /// <summary>Label for the list row when there are no weekday chips: "Every day" or "Once · Dec 15, 2026".</summary>
    public static string? RowLabel(ReminderItem r) => r.Repeat switch
    {
        RepeatMode.Daily => "Every day",
        RepeatMode.Once => r.OnceDate is { } d ? $"Once · {d.ToString("MMM d, yyyy", CultureInfo.InvariantCulture)}" : "Once",
        _ => r.Days == Weekdays.All ? "Every day" : null,
    };

    /// <summary>Text under the message in the alert popup.</summary>
    public static string RepeatSummary(ReminderItem r)
    {
        switch (r.Repeat)
        {
            case RepeatMode.Once: return "Once";
            case RepeatMode.Daily: return "Repeats every day";
        }
        if (r.Days == Weekdays.All) return "Repeats every day";
        if (r.Days == Weekdays.Work) return "Repeats Mon – Fri";
        if (r.Days == Weekdays.Weekend) return "Repeats Sat, Sun";
        var names = Enumerable.Range(0, 7).Where(i => (r.Days & WeekdaysExtensions.FromIndex(i)) != 0).Select(i => DayNames[i]);
        return "Repeats " + string.Join(", ", names);
    }

    public static string DayName(int index) => DayNames[index];

    public static string PopupHeader(DateTime at) =>
        $"{at:HH:mm} · {at.ToString("dddd, MMM d", CultureInfo.InvariantCulture).ToUpperInvariant()}";
}
