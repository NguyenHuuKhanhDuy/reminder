# Releasing Reminders

Releases are built by `.github/workflows/release.yml` (Velopack + GitHub Releases, Windows x64 only).

## Cut a release

1. Make sure `main` is green (`dotnet test Reminder.sln --filter "Category!=Screenshots"`).
2. Tag and push (the version comes from the tag, `v` stripped):
   ```powershell
   git tag v0.2.0
   git push origin v0.2.0
   ```
3. The workflow builds, runs the tests, publishes `win-x64` self-contained, packs with `vpk` (installer, full package, delta against the previous release), uploads a GitHub release named `Reminders v0.2.0`, renames the installer to `Reminder-0.2.0-win-Setup.exe`, then checks that `releases/latest/download/releases.win.json` lists the version. A red check means installed apps would not see the update.
4. Run the workflow manually (Actions → Release → Run workflow) for a dry run: it builds a throwaway `0.0.1-ci.N` package and publishes nothing.

Use semantic versions (`MAJOR.MINOR.PATCH`). Pre-release suffixes are not offered to users.

Release notes become the "What's new" list in the update dialog. Write them as bullets; prefix a bullet with `NEW:` or `FIX:` to get the coloured tag.

## One-time setup

- Set `Reminder:Update:RepoUrl` in `src/Reminder.App/appsettings.json` to the GitHub repository that holds the releases. While it is empty, updates are disabled and the app says so.
- The repository (or a separate release repository) **must be public**: the in-app updater and the workflow's verify step read the feed anonymously. A private repository answers 404 and installed apps would never see an update. Do not embed an access token in the app.

## How users get updates

- Installed copies (from `Reminder-<version>-win-Setup.exe`) check the feed ~10 s after start, at most once an hour, and again every 30 minutes while the app keeps running in the tray, when **Check for updates automatically** is on. A one-time toast, an orange chip in the footer (`v0.1.0 → 0.2.0`), a tray item and a dot on the tray icon announce it; the chip opens the update dialog with **Update now**, **Remind me later** and **Skip this version**.
- After downloading, the user chooses **Restart now** (blocked while a reminder popup is open) or **Restart later** (installed when the app next exits).
- The footer version chip checks manually on click (hover shows "Check for updates") and reports Checking… / Up to date / Couldn’t check · Retry.
- Builds that were not installed by the installer (`dotnet run`, unzipped publish) show "Updates are only available in the installed version".
- The only network request is the public GitHub release feed. No reminders or personal data are sent. With the setting off there is no request until the button is pressed.

## Important details

- **Pack id is `ReminderApp`, not `Reminder`.** Velopack installs to `%LOCALAPPDATA%\ReminderApp`; the app keeps its database and logs in `%LOCALAPPDATA%\Reminder`. Different folders guarantee an update or uninstall never touches user data. Do not change the pack id.
- `vpk` and the `Velopack` NuGet package must be the same version (`VELOPACK_VERSION` in the workflow and `Directory.Packages.props`). The workflow fails early on a mismatch.
- Start with Windows is only written for installed builds (HKCU `Run`, `--background`).

## Rollback

Installed apps never downgrade. To roll back a bad release, publish a fixed higher version (for example `v0.2.1`). If a release must disappear immediately, delete its assets/release on GitHub so the feed stops offering it; users who already updated keep that version until the fix ships.

## Known limitations

- Windows x64 only. No macOS or Linux packaging.
- Installers are **not code-signed**, so Windows SmartScreen may warn on first install. Signing (SignPath, Azure Trusted Signing or a certificate) is a follow-up.
- The workflow has not been run yet; do a manual dry run first (step 4).
