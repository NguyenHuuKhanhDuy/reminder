using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Threading;
using Microsoft.Extensions.DependencyInjection;
using Reminder.App.ViewModels;
using Reminder.App.Views;
using Reminder.Core.Interfaces;
using Reminder.Core.Models;
using Reminder.Core.Services;

namespace Reminder.App.Services;

/// <summary>Owns the windows: main, editor, update dialog, toast and the alert popup. All methods run on the UI thread.</summary>
public sealed class AppShell : IAppShell
{
    private static readonly TimeSpan TypingGrace = TimeSpan.FromMilliseconds(1500);
    private static readonly TimeSpan RingInterval = TimeSpan.FromSeconds(4);
    private static readonly TimeSpan RingLimit = TimeSpan.FromMinutes(5);

    private readonly IServiceProvider _sp;
    private readonly IClassicDesktopStyleApplicationLifetime _lifetime;
    private MainWindow? _main;
    private EditorWindow? _editor;
    private UpdateWindow? _update;
    private ToastWindow? _toast;
    private PopupWindow? _popup;
    private PopupViewModel? _popupVm;
    private DispatcherTimer? _ringTimer;
    private string? _ringId;
    private DateTime _ringUntil;

    public AppShell(IServiceProvider sp, IClassicDesktopStyleApplicationLifetime lifetime)
    {
        _sp = sp; _lifetime = lifetime;
    }

    public event EventHandler? TrayStateChanged;
    public void RaiseTrayStateChanged() => TrayStateChanged?.Invoke(this, EventArgs.Empty);

    public bool IsExiting { get; private set; }
    public bool IsPopupOpen => _popup is not null;

    public MainWindow EnsureMain()
    {
        if (_main is not null) return _main;
        var vm = _sp.GetRequiredService<MainViewModel>();
        var settings = _sp.GetRequiredService<IApplicationSettingsService>();
        _main = new MainWindow
        {
            DataContext = vm,
            HideInsteadOfClose = () => settings.Current.HideToTrayOnClose,
            RequestExit = Exit,
        };
        return _main;
    }

    public void ShowMain()
    {
        var w = EnsureMain();
        if (!w.IsVisible) w.Show();
        if (w.WindowState == WindowState.Minimized) w.WindowState = WindowState.Normal;
        w.Activate();
        _ = _sp.GetRequiredService<MainViewModel>().ReloadAsync();
    }

    public void OpenEditor(ReminderItem? item, bool forceEnable = false, ReminderItem? prefill = null)
    {
        if (_editor is not null) { _editor.Activate(); return; }
        var vm = new EditorViewModel(_sp.GetRequiredService<ReminderService>(), _sp.GetRequiredService<ISoundPlayer>(),
            _sp.GetRequiredService<IClock>(), _sp.GetRequiredService<IApplicationSettingsService>().Current, item, forceEnable);
        if (prefill is not null) { vm.Message = prefill.Message; vm.Hour = prefill.Time.Hour.ToString("00"); vm.Minute = prefill.Time.Minute.ToString("00"); }
        var w = new EditorWindow { DataContext = vm };
        vm.CloseRequested += _ => w.Close();
        vm.DeleteRequested += async r =>
        {
            var detail = $"{Reminder.Core.Scheduling.ReminderFormat.Time(r.Time)} · {Reminder.Core.Scheduling.ReminderFormat.RepeatSummary(r)}";
            var confirm = new ConfirmWindow("Delete this reminder?", r.Message, detail, "Delete");
            _ = confirm.ShowDialog(w);
            if (!await confirm.Completion) return;
            try { await _sp.GetRequiredService<ReminderService>().DeleteAsync(r.Id); w.Close(); }
            catch (Exception) { vm.Error = "Couldn’t delete the reminder. Try again."; }
        };
        w.Closed += (_, _) => { _editor = null; };
        _editor = w;
        if (_main is { IsVisible: true } main) _ = w.ShowDialog(main);
        else { w.Show(); w.Activate(); }
    }

    private QuickAddWindow? _quick;

    /// <summary>Ctrl+Alt+R: the compact add box. "More options" hands what was typed to the full editor.</summary>
    public void OpenQuickAdd()
    {
        if (_quick is not null) { _quick.Activate(); return; }
        var vm = new QuickAddViewModel(_sp.GetRequiredService<ReminderService>(), _sp.GetRequiredService<IClock>(),
            _sp.GetRequiredService<IApplicationSettingsService>().Current);
        var w = new QuickAddWindow { DataContext = vm };
        vm.CloseRequested += saved =>
        {
            w.Close();
            if (saved) _ = _sp.GetRequiredService<MainViewModel>().ReloadAsync();
        };
        vm.MoreOptionsRequested += item => OpenEditor(null, prefill: item);
        w.Closed += (_, _) => _quick = null;
        _quick = w;
        w.Show();
    }

    public void OpenUpdateDialog()
    {
        if (_update is not null) { _update.Activate(); return; }
        var vm = _sp.GetRequiredService<UpdateViewModel>();
        vm.Refresh();
        _update = new UpdateWindow { DataContext = vm };
        _update.Closed += (_, _) => _update = null;
        if (_main is { IsVisible: true } main) _update.Show(main); else _update.Show();
        _update.Activate();
    }

    public void ShowToast()
    {
        if (_toast is not null) return;
        var vm = _sp.GetRequiredService<UpdateViewModel>();
        vm.Refresh();
        _toast = new ToastWindow { DataContext = vm };
        _toast.Closed += (_, _) => _toast = null;
        _toast.Show();
    }

    public async Task<bool> ConfirmAsync(string title, string name, string detail, string confirmLabel)
    {
        var w = new ConfirmWindow(title, name, detail, confirmLabel);
        if (_main is { IsVisible: true } main) _ = w.ShowDialog(main); else { w.Show(); w.Activate(); }
        return await w.Completion;
    }

    /// <summary>Shows reminders that are due. Reminders arriving while a popup is open join it instead of opening another.</summary>
    public void ShowDue(IReadOnlyList<DueItem> due)
    {
        if (due.Count == 0) return;
        PlaySound(due);

        if (_popupVm is not null) { _popupVm.Add(due); return; }

        var vm = new PopupViewModel(_sp.GetRequiredService<SchedulerService>());
        vm.Add(due);
        var w = new PopupWindow { DataContext = vm };
        vm.Empty += () => w.Close();
        w.Closed += (_, _) => { _popup = null; _popupVm = null; StopRinging(); RaiseTrayStateChanged(); };
        _popup = w; _popupVm = vm;
        w.Show();
        // Do not steal focus while the user is typing; take it once they have been idle for a moment.
        if (_sp.GetRequiredService<IIdleDetector>().IdleFor >= TypingGrace) w.Activate();
        else DispatcherTimer.RunOnce(() => { if (_popup == w && _sp.GetRequiredService<IIdleDetector>().IdleFor >= TypingGrace) w.Activate(); }, TypingGrace);
    }

    /// <summary>Rings now, then again every few seconds while the popup stays open (stops on close, or after a few minutes).</summary>
    private void PlaySound(IReadOnlyList<DueItem> due)
    {
        var id = due.Select(d => d.Reminder.SoundId).FirstOrDefault(s => s != Sounds.Silent);
        if (id is null) return;
        var player = _sp.GetRequiredService<ISoundPlayer>();
        var cfg = _sp.GetRequiredService<IApplicationSettingsService>().Current;
        if (cfg.SilentWhenDoNotDisturb && _sp.GetRequiredService<IDoNotDisturb>().IsActive) return;
        player.Play(id, cfg.SoundVolume);
        if (!cfg.RepeatSoundUntilDismissed) return;
        _ringUntil = DateTime.UtcNow + RingLimit;
        _ringId = id;
        if (_ringTimer is not null) return;
        _ringTimer = new DispatcherTimer { Interval = RingInterval };
        _ringTimer.Tick += (_, _) =>
        {
            if (_popup is null || DateTime.UtcNow >= _ringUntil || _ringId is null) { StopRinging(); return; }
            player.Play(_ringId, _sp.GetRequiredService<IApplicationSettingsService>().Current.SoundVolume);
        };
        _ringTimer.Start();
    }

    private void StopRinging()
    {
        _ringTimer?.Stop();
        _ringTimer = null;
        _ringId = null;
        _sp.GetRequiredService<ISoundPlayer>().Stop();
    }

    public void Exit()
    {
        if (IsExiting) return;
        IsExiting = true;
        if (_main is not null) _main.IsExiting = true;
        _lifetime.Shutdown();
    }
}
