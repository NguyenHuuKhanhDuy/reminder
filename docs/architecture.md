# Architecture

C# / .NET 8, Avalonia 11 (MVVM, compiled bindings), CommunityToolkit.Mvvm, EF Core + SQLite, Velopack. Windows only.

```
Reminder.Core            no UI, no OS code
  Models/                ReminderItem, RepeatMode, Weekdays, AppSettings, Sounds
  Scheduling/            ReminderSchedule (Next, validation), ReminderFormat (text for the UI)
  Services/              ReminderService (CRUD + Changed), SchedulerEngine (pure rules), SchedulerService (timer),
                         UpdateCoordinator (update state machine)
  Interfaces/            IClock, repositories, sound, hotkey, power, idle, startup
Reminder.Infrastructure  AppPaths, EF Core DbContext, repository, key/value store, settings service
Reminder.Platform        Windows: startup registry, power events, idle time, cursor, Ctrl+Alt+R hotkey, sound
Reminder.App             Avalonia UI + composition: Program, App (tray), AppShell (windows), ViewModels, Views, Themes
```

## Scheduling

`ReminderSchedule.Next(reminder, after)` is a pure function over local wall-clock time. `SchedulerEngine.Poll(reminders, now)` returns
what became due in (last check, now]; because the last-check time is persisted, catch-up after sleep, a clock change or a restart is the
same code path. Rules: occurrences older than 12 h are dropped, only the latest per reminder is kept, anything later than 2 minutes after
its time is marked "missed", paused time is skipped (not queued), snoozes are persisted. `SchedulerService` arms one timer for the
earliest upcoming moment (max 60 s) and re-polls on edits, `PowerModeChanged.Resume` and `TimeChanged`.

State that must survive restarts (last check, snoozes, pause) is one JSON value in the `KeyValues` table; settings are another.

## Windows and popup

`AppShell` owns the windows. The alert popup is a borderless, topmost, non-taskbar window covering the work area of the monitor under
the cursor. It is shown with `ShowActivated=false` and only activated when the user has been idle for 1.5 s, so it does not take
keyboard focus while someone is typing. Reminders that arrive while it is open join it.

## Data

`%LOCALAPPDATA%\Reminder\reminder.db` (schema created with `EnsureCreated`; a database that cannot be opened is copied to `.bak`),
`logs\`. Override with `REMINDER_DATA_DIR`. Reminder text is never logged.
