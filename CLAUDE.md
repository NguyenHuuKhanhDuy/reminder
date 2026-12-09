# Reminders: guide for agents

Local-first Windows reminder app: tray icon, center-screen popup, snooze, auto-update. C# / .NET 8, Avalonia 11, CommunityToolkit.Mvvm, EF Core SQLite, Velopack (updates via GitHub Releases). Modelled on the sibling project `snaply` (same stack, packaging and release flow). The user writes in Vietnamese; reply in Vietnamese, keep code/identifiers in English. UI text is English. Windows only.

Design: https://claude.ai/artifact/Wgak6zG3g5ahK4Ek1SvivH (main window, editor, popup, tray menu, update dialog, toast).

## Projects (src/)
| Project | Holds |
|---|---|
| `Reminder.Core` | Models, `Scheduling/ReminderSchedule` (next occurrence, validation), `Services/SchedulerEngine` (pure rules: due, catch-up, snooze, pause), `SchedulerService` (timer), `ReminderService`, `UpdateCoordinator`, interfaces |
| `Reminder.Infrastructure` | `Persistence.cs`: `AppPaths`, `ReminderDbContext`, repository, key/value store, `ApplicationSettingsService` |
| `Reminder.Platform` | Windows only: `WindowsStartupRegistration` (HKCU Run `--background`), power events, idle time, cursor, `WindowsHotkeyService` (Ctrl+Alt+R), `WindowsSoundPlayer` (synthesised tones) |
| `Reminder.App` | `Program` (Velopack first, single instance), `App.axaml.cs` (composition, tray), `Services/AppShell` (windows), `ViewModels/`, `Views/`, `Themes/Styles.axaml` |

## Build, run, test
```powershell
dotnet build Reminder.sln
dotnet run --project src/Reminder.App
dotnet test Reminder.sln --filter "Category!=Screenshots"
```
Icons: the design's SVGs live in `tools/icons/`; `powershell -ExecutionPolicy Bypass -File tools/icongen.ps1` renders them (needs Edge or Chrome) to `src/Reminder.App/Assets` (app ico/png, white and dark tray icons with update-dot variants). The tray picks white or dark from the Windows taskbar theme.

`REMINDER_DATA_DIR` points the app at another data folder (use it for experiments so the real database is untouched). Debug builds use their own single-instance scope.

## Invariants
- `Core` has no UI or OS code; the scheduler is tested with plain `DateTime`s (no clocks, no timers).
- Times are local wall-clock (`DateTime` / `TimeOnly`); a 15:30 reminder stays 15:30 across DST.
- The entity is `ReminderItem` (a type named `Reminder` would clash with the root namespace).
- Pack id is `ReminderApp`, data folder is `Reminder`: never make them equal. `vpk` version must equal the `Velopack` package version.
- Never log reminder text. Expected failures are `Result`, not exceptions.
- Updates and Start with Windows only work for installed builds; dev builds explain that instead of acting.

## Conventions
- Spec-driven with OpenSpec: `openspec/changes/<name>/{proposal,design,tasks}.md` + `specs/`. Commands `/opsx:propose`, `/opsx:apply`, `/opsx:archive`. Tick `tasks.md` as you finish.
- Prefer the file tools over heredocs in bash (large heredocs break here).
- State honestly what was and was not verified (unit tests and a launch smoke test are not a manual desktop check).
