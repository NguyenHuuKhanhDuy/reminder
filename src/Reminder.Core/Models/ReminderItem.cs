namespace Reminder.Core.Models;

public enum RepeatMode { Once = 0, Daily = 1, Custom = 2 }

[Flags]
public enum Weekdays
{
    None = 0, Mon = 1, Tue = 2, Wed = 4, Thu = 8, Fri = 16, Sat = 32, Sun = 64,
    Work = Mon | Tue | Wed | Thu | Fri, Weekend = Sat | Sun, All = Work | Weekend,
}

public static class WeekdaysExtensions
{
    public static Weekdays From(DayOfWeek d) => d switch
    {
        DayOfWeek.Monday => Weekdays.Mon, DayOfWeek.Tuesday => Weekdays.Tue, DayOfWeek.Wednesday => Weekdays.Wed,
        DayOfWeek.Thursday => Weekdays.Thu, DayOfWeek.Friday => Weekdays.Fri, DayOfWeek.Saturday => Weekdays.Sat,
        _ => Weekdays.Sun,
    };

    /// <summary>Index 0 = Monday ... 6 = Sunday, the order shown in the UI.</summary>
    public static Weekdays FromIndex(int i) => (Weekdays)(1 << i);
}

public sealed class ReminderItem
{
    public const int MaxMessageLength = 200;

    public Guid Id { get; set; } = Guid.NewGuid();
    public string Message { get; set; } = "";
    public TimeOnly Time { get; set; } = new(9, 0);
    public RepeatMode Repeat { get; set; } = RepeatMode.Daily;
    public Weekdays Days { get; set; } = Weekdays.Work;
    public DateOnly? OnceDate { get; set; }
    public bool Enabled { get; set; } = true;
    public string SoundId { get; set; } = Sounds.Chime;
    public int SnoozeMinutes { get; set; } = 5;
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }

    public ReminderItem Clone() => (ReminderItem)MemberwiseClone();
}

public static class Sounds
{
    public const string Chime = "chime", Bell = "bell", SoftPing = "softping", Digital = "digital", Silent = "silent";
    public static readonly string[] All = [Chime, Bell, SoftPing, Digital, Silent];
    public static readonly int[] SnoozeChoices = [5, 10, 15, 30, 60];
    public static readonly int[] PopupSnoozeChoices = [5, 10, 30];

    public static string DisplayName(string id) => id switch
    {
        Chime => "Chime", Bell => "Bell", SoftPing => "Soft ping", Digital => "Digital", Silent => "Silent", _ => id,
    };

    public static string SnoozeLabel(int minutes) => minutes % 60 == 0
        ? (minutes == 60 ? "1 hour" : $"{minutes / 60} hours")
        : $"{minutes} minutes";
}

public sealed class AppSettings
{
    public bool HideToTrayOnClose { get; set; } = true;
    public bool AutoCheckUpdates { get; set; } = true;
    public DateTime? LastUpdateCheckUtc { get; set; }
    public string? SkippedVersion { get; set; }
    public string? ToastShownForVersion { get; set; }
    public string DefaultSoundId { get; set; } = Sounds.Chime;
    /// <summary>0-100, applied on top of the system volume.</summary>
    public int SoundVolume { get; set; } = 70;
    public bool RepeatSoundUntilDismissed { get; set; } = true;
    public bool SilentWhenDoNotDisturb { get; set; }

    public AppSettings Clone() => (AppSettings)MemberwiseClone();
}
