using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Platform;
using Avalonia.Threading;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Reminder.App.Services;
using Reminder.App.ViewModels;
using Reminder.Core.Interfaces;
using Reminder.Core.Services;
using Reminder.Infrastructure;
using Reminder.Platform;
using Serilog;

namespace Reminder.App;

public partial class App : Application
{
    private ServiceProvider? _services;
    private AppShell? _shell;
    private TrayIcon? _tray;
    private readonly Dictionary<string, WindowIcon> _trayIcons = new();
    private bool _trayRebuildQueued;
    private DispatcherTimer? _updateTimer;

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            try { Start(desktop); }
            catch (Exception ex)
            {
                // Never leave a hidden process behind with no window and no tray.
                Log.Error(ex, "Startup failed");
                desktop.Shutdown(1);
            }
        }
        base.OnFrameworkInitializationCompleted();
    }

    private void Start(IClassicDesktopStyleApplicationLifetime desktop)
    {
        var config = new ConfigurationBuilder()
            .SetBasePath(AppContext.BaseDirectory)
            .AddJsonFile("appsettings.json", optional: true)
            .AddEnvironmentVariables("REMINDER_")
            .Build();
        var dataDir = Environment.GetEnvironmentVariable("REMINDER_DATA_DIR");
        if (string.IsNullOrWhiteSpace(dataDir)) dataDir = config["Reminder:DataDirectory"];
        var paths = new AppPaths(dataDir);

        Log.Logger = new LoggerConfiguration()
            .MinimumLevel.Information()
            .WriteTo.File(Path.Combine(paths.LogsDirectory, "reminder-.log"), rollingInterval: RollingInterval.Day, retainedFileCountLimit: 7)
            .CreateLogger();

        Database.Initialize(paths.DatabasePath);

        var sc = new ServiceCollection();
        sc.AddSingleton<IConfiguration>(config);
        sc.AddLogging(b => b.AddSerilog(Log.Logger, dispose: false));
        sc.AddReminderApplication(paths);
        _services = sc.BuildServiceProvider();

        _shell = new AppShell(_services, desktop);
        var main = _services.GetRequiredService<MainViewModel>();
        main.Shell = _shell;
        var update = _services.GetRequiredService<UpdateViewModel>();
        update.OpenDialog = _shell.OpenUpdateDialog;
        var coordinator = _services.GetRequiredService<UpdateCoordinator>();
        coordinator.IsPopupOpen = () => _shell.IsPopupOpen;

        // Installed builds re-register the startup entry so it follows the app after an update.
        _services.GetRequiredService<WindowsStartupRegistration>().Refresh();

        var scheduler = _services.GetRequiredService<SchedulerService>();
        scheduler.BatchDue += due => Dispatcher.UIThread.Post(() => _shell.ShowDue(due));
        scheduler.PauseChanged += (_, _) => QueueTrayRebuild();
        _shell.TrayStateChanged += (_, _) => QueueTrayRebuild();
        _services.GetRequiredService<ReminderService>().Changed += (_, _) => QueueTrayRebuild();
        coordinator.Changed += async (_, _) =>
        {
            QueueTrayRebuild();
            if (coordinator.State == UpdateState.Available && await coordinator.TakeToastAsync())
                Dispatcher.UIThread.Post(() => _shell.ShowToast());
        };

        var hotkey = _services.GetRequiredService<IHotkeyService>();
        hotkey.Register(() => Dispatcher.UIThread.Post(() => _shell.OpenEditor(null)));

        BuildTray();

        Program.Instance?.Listen(cmd => Dispatcher.UIThread.Post(() => Handle(cmd)));
        desktop.Exit += (_, _) => Shutdown(hotkey, scheduler);

        _ = main.ReloadAsync();
        _ = scheduler.StartAsync();
        if (Program.InitialCommand != StartupCommand.Background) _shell.ShowMain();
        if (Program.InitialCommand == StartupCommand.QuickAdd) _shell.OpenEditor(null);

        StartUpdateChecks(coordinator);
    }

    private void Handle(StartupCommand cmd)
    {
        if (_shell is null) return;
        switch (cmd)
        {
            case StartupCommand.Open: _shell.ShowMain(); break;
            case StartupCommand.QuickAdd: _shell.OpenEditor(null); break;
        }
    }

    private void StartUpdateChecks(UpdateCoordinator coordinator)
    {
        // First check ~10 s after start, then every 30 minutes while the app lives in the tray.
        DispatcherTimer.RunOnce(() => _ = coordinator.CheckAsync(manual: false), TimeSpan.FromSeconds(10));
        _updateTimer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(30) };
        _updateTimer.Tick += (_, _) => _ = coordinator.CheckAsync(manual: false);
        _updateTimer.Start();
    }

    private void Shutdown(IHotkeyService hotkey, SchedulerService scheduler)
    {
        try
        {
            if (_tray is not null) _tray.IsVisible = false;
            hotkey.Dispose();
            scheduler.Dispose();
        }
        finally { Log.CloseAndFlush(); }
    }

    // ---- Tray ----

    private void BuildTray()
    {
        foreach (var name in new[] { "tray-white", "tray-white-update", "tray-dark", "tray-dark-update" })
            using (var s = AssetLoader.Open(new Uri($"avares://Reminder/Assets/{name}.png"))) _trayIcons[name] = new WindowIcon(s);
        // A light taskbar needs the dark icon and the other way round; follow the system setting live.
        _services!.GetRequiredService<WindowsTaskbarTheme>().Changed += (_, _) => QueueTrayRebuild();
        _tray = new TrayIcon { ToolTipText = "Reminders", IsVisible = true };
        _tray.Clicked += (_, _) => _shell?.ShowMain();
        TrayIcon.SetIcons(this, new TrayIcons { _tray });
        RebuildTray();
    }

    private void QueueTrayRebuild()
    {
        if (_trayRebuildQueued) return;
        _trayRebuildQueued = true;
        Dispatcher.UIThread.Post(() => { _trayRebuildQueued = false; RebuildTray(); });
    }

    private void RebuildTray()
    {
        if (_tray is null || _services is null || _shell is null) return;
        var main = _services.GetRequiredService<MainViewModel>();
        var update = _services.GetRequiredService<UpdateCoordinator>();
        var scheduler = _services.GetRequiredService<SchedulerService>();
        var startup = _services.GetRequiredService<IStartupRegistration>();

        var menu = new NativeMenu();

        var next = main.NextForTray();
        if (next is { } n)
        {
            menu.Add(new NativeMenuItem($"NEXT · {n.Time}") { IsEnabled = false });
            menu.Add(new NativeMenuItem(Trim(n.Message, 48)) { IsEnabled = false });
        }
        else menu.Add(new NativeMenuItem("No upcoming reminders") { IsEnabled = false });
        menu.Add(new NativeMenuItemSeparator());

        if (update.HasUpdate && update.Available is { } a)
        {
            var upd = new NativeMenuItem($"●  Update to version {a.Version}");
            upd.Click += (_, _) => _shell.OpenUpdateDialog();
            menu.Add(upd);
        }
        var open = new NativeMenuItem("Open Reminders");
        open.Click += (_, _) => _shell.ShowMain();
        menu.Add(open);
        var quick = new NativeMenuItem("Quick add reminder") { Gesture = new Avalonia.Input.KeyGesture(Avalonia.Input.Key.R, Avalonia.Input.KeyModifiers.Control | Avalonia.Input.KeyModifiers.Alt) };
        quick.Click += (_, _) => _shell.OpenEditor(null);
        menu.Add(quick);
        menu.Add(new NativeMenuItemSeparator());

        if (scheduler.PausedUntil is { } until)
        {
            menu.Add(new NativeMenuItem($"Paused until {until:HH:mm}") { IsEnabled = false });
            var resume = new NativeMenuItem("Resume reminders");
            resume.Click += (_, _) => scheduler.Resume();
            menu.Add(resume);
        }
        else
        {
            var p1 = new NativeMenuItem("Pause for 1 hour");
            p1.Click += (_, _) => scheduler.PauseFor(TimeSpan.FromHours(1));
            var p2 = new NativeMenuItem("Pause until tomorrow morning");
            p2.Click += (_, _) => scheduler.PauseUntilTomorrowMorning();
            menu.Add(p1); menu.Add(p2);
        }

        menu.Add(new NativeMenuItemSeparator());
        var sw = new NativeMenuItem("Start with Windows")
        {
            ToggleType = NativeMenuItemToggleType.CheckBox, IsChecked = startup.IsEnabled, IsEnabled = startup.IsSupported,
        };
        sw.Click += (_, _) =>
        {
            main.StartWithWindows = !startup.IsEnabled;
            main.NotifyStartupChanged();
            QueueTrayRebuild();
        };
        menu.Add(sw);
        var exit = new NativeMenuItem("Exit");
        exit.Click += (_, _) => _shell.Exit();
        menu.Add(exit);
        menu.Add(new NativeMenuItem($"Version {update.CurrentVersion}") { IsEnabled = false });

        _tray.Menu = menu;
        var tone = _services.GetRequiredService<WindowsTaskbarTheme>().IsLight ? "dark" : "white";
        _tray.Icon = _trayIcons[$"tray-{tone}{(update.HasUpdate ? "-update" : "")}"];
        _tray.ToolTipText = update.HasUpdate ? "Reminders — update available" : "Reminders";
    }

    private static string Trim(string s, int max) => s.Length <= max ? s : s[..(max - 1)] + "…";
}
