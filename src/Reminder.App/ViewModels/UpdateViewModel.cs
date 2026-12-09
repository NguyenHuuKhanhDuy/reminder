using System.Collections.ObjectModel;
using Avalonia.Media;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Reminder.Core.Interfaces;
using Reminder.Core.Services;

namespace Reminder.App.ViewModels;

public sealed record ReleaseNote(string Tag, string Text, IBrush TagBackground, IBrush TagForeground);

/// <summary>State shared by the banner, toast and update dialog; all of it comes from <see cref="UpdateCoordinator"/>.</summary>
public sealed partial class UpdateViewModel : ObservableObject
{
    private readonly UpdateCoordinator _c;
    private readonly IApplicationSettingsService _settings;

    public UpdateViewModel(UpdateCoordinator coordinator, IApplicationSettingsService settings)
    {
        _c = coordinator; _settings = settings;
        _c.Changed += (_, _) => Dispatcher.UIThread.Post(Refresh);
        _settings.Changed += (_, _) => Dispatcher.UIThread.Post(() => OnPropertyChanged(nameof(AutoCheck)));
    }

    /// <summary>Opens the dialog; set by the shell.</summary>
    public Action? OpenDialog { get; set; }

    public string CurrentVersion => _c.CurrentVersion;
    public string VersionLabel => "v" + _c.CurrentVersion;

    public bool BannerVisible => _c.BannerVisible;
    public bool HasUpdate => _c.HasUpdate;
    public string NewVersion => _c.Available?.Version ?? "";
    public string BannerTitle => $"Version {NewVersion} is available.";
    public string BannerSub => $"You have {CurrentVersion}.";
    public string DialogDetail => $"Reminders {NewVersion} · {SizeText}".TrimEnd(' ', '·');
    public string SizeText => _c.Available is { SizeBytes: > 0 } a ? $"{a.SizeBytes / 1_048_576.0:0.#} MB" : "";
    public string ToastTitle => $"Version {NewVersion} is available";
    public string ToastSummary => Notes.Count > 0 ? Notes[0].Text : "A new version of Reminders is ready to install.";

    public bool IsAvailable => _c.State is UpdateState.Available or UpdateState.Failed or UpdateState.Idle or UpdateState.UpToDate or UpdateState.Checking;
    public bool IsDownloading => _c.State == UpdateState.Downloading;
    public bool IsReady => _c.State == UpdateState.Ready;
    public int Progress => _c.Progress;
    public string ProgressText => _c.Available is { SizeBytes: > 0 } a
        ? $"{a.SizeBytes * _c.Progress / 100.0 / 1_048_576.0:0.#} of {a.SizeBytes / 1_048_576.0:0.#} MB"
        : $"{_c.Progress}%";
    public bool HasMessage => !string.IsNullOrEmpty(_c.Message);
    public string Message => _c.Message ?? "";
    public bool IsBusy => _c.IsBusy;
    public bool CanRestartNow => _c.CanRestartNow;
    public bool InstallScheduled => _c.InstallScheduled;

    public bool AutoCheck
    {
        get => _settings.Current.AutoCheckUpdates;
        set { if (value != _settings.Current.AutoCheckUpdates) _ = _settings.UpdateAsync(s => s.AutoCheckUpdates = value); }
    }

    public ObservableCollection<ReleaseNote> Notes { get; } = new();

    public void Refresh()
    {
        Notes.Clear();
        foreach (var n in ParseNotes(_c.Available?.NotesMarkdown)) Notes.Add(n);
        OnPropertyChanged(string.Empty); // everything is derived from the coordinator
    }

    /// <summary>Release notes are markdown bullets; "NEW:" / "FIX:" prefixes become the coloured tags in the dialog.</summary>
    internal static IEnumerable<ReleaseNote> ParseNotes(string? markdown)
    {
        if (string.IsNullOrWhiteSpace(markdown)) yield break;
        foreach (var raw in markdown.Split('\n'))
        {
            var line = raw.Trim().TrimStart('-', '*', '•').Trim();
            if (line.Length == 0 || line.StartsWith('#')) continue;
            if (line.StartsWith("NEW:", StringComparison.OrdinalIgnoreCase)) yield return new("NEW", line[4..].Trim(), Brush.Parse("#DCFCE7"), Brush.Parse("#166534"));
            else if (line.StartsWith("FIX:", StringComparison.OrdinalIgnoreCase)) yield return new("FIX", line[4..].Trim(), Brush.Parse("#FEF3C7"), Brush.Parse("#92400E"));
            else yield return new("", line, Brushes.Transparent, Brush.Parse("#27272A"));
        }
    }

    [RelayCommand] private Task CheckNow() => _c.CheckAsync(manual: true);
    [RelayCommand] private Task UpdateNow() => _c.DownloadAsync();
    [RelayCommand] private void Later() => _c.Dismiss();
    [RelayCommand] private Task Skip() => _c.SkipAsync();
    [RelayCommand] private void RestartNow() => _c.RestartNow();
    [RelayCommand] private void RestartLater() => _c.InstallOnNextLaunch();
    [RelayCommand] private void ShowDialog() => OpenDialog?.Invoke();
}
