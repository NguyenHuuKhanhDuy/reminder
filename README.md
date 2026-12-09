# Reminders

A small Windows app that keeps recurring reminders (drink water, stand up, push your code) and shows a hard-to-miss popup in the middle of the screen at the right time. It lives in the tray, starts with Windows if you want, and updates itself.

- Reminders: once, daily or on chosen weekdays; on/off switch; search; All / Today / Off tabs
- Popup: snooze 5 / 10 / 30 min or Done; several reminders at once share one popup; it does not grab the keyboard while you type
- Catches up after sleep (reminders missed in the last 12 hours show once, marked as missed)
- Tray: next reminder, quick add (Ctrl+Alt+R), pause for an hour or until tomorrow morning, start with Windows
- Updates through GitHub Releases (Velopack); your data is never touched by an update

## Build

Needs the .NET 8 SDK on Windows.

```powershell
dotnet build Reminder.sln
dotnet run --project src/Reminder.App
dotnet test Reminder.sln --filter "Category!=Screenshots"
```

Data lives in `%LOCALAPPDATA%\Reminder`. Releases: see [docs/releasing.md](docs/releasing.md). Structure: [docs/architecture.md](docs/architecture.md).

## Status

Implemented and covered by unit tests: scheduling rules (including catch-up, snooze, pause), persistence, update state machine, editor logic. Not yet verified on a real desktop session: popup focus behaviour while typing, tray menu look, sleep/wake, Start with Windows, hotkey conflicts, the full install and update flow. Installers are unsigned.
