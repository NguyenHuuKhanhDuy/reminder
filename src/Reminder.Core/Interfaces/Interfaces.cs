using Reminder.Core.Common;
using Reminder.Core.Models;

namespace Reminder.Core.Interfaces;

public interface IClock { DateTime Now { get; } }

public sealed class SystemClock : IClock { public DateTime Now => DateTime.Now; }

public interface IReminderRepository
{
    Task<IReadOnlyList<ReminderItem>> ListAsync(CancellationToken ct = default);
    Task AddAsync(ReminderItem item, CancellationToken ct = default);
    Task UpdateAsync(ReminderItem item, CancellationToken ct = default);
    Task DeleteAsync(Guid id, CancellationToken ct = default);
}

/// <summary>Small persisted string values (settings, scheduler state).</summary>
public interface IKeyValueStore
{
    string? Get(string key);
    void Set(string key, string value);
}

public interface IApplicationSettingsService
{
    AppSettings Current { get; }
    Task UpdateAsync(Action<AppSettings> change, CancellationToken ct = default);
    event EventHandler? Changed;
}

public interface ISoundPlayer
{
    /// <param name="volume">0-100, on top of the system volume.</param>
    void Play(string soundId, int volume = 70);
    void Stop();
}

/// <summary>True while Windows "Do not disturb" (Focus assist) is on.</summary>
public interface IDoNotDisturb
{
    bool IsActive { get; }
}

public interface IStartupRegistration
{
    bool IsSupported { get; }
    bool IsEnabled { get; }
    Result Set(bool enabled);
}

public interface IHotkeyService : IDisposable
{
    /// <summary>Registers Ctrl+Alt+R. Returns false when another app owns it.</summary>
    bool Register(Action onPressed);
    bool IsRegistered { get; }
}

/// <summary>Raised when the PC wakes from sleep or the system clock is changed.</summary>
public interface IPowerEvents
{
    event EventHandler? ResumedOrClockChanged;
}

public interface IIdleDetector
{
    /// <summary>Time since the user last pressed a key or moved/clicked the mouse.</summary>
    TimeSpan IdleFor { get; }
}
