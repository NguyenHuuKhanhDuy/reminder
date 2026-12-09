using Microsoft.Extensions.DependencyInjection;
using Reminder.App.Services;
using Reminder.App.ViewModels;
using Reminder.Core.Interfaces;
using Reminder.Core.Services;
using Reminder.Infrastructure;
using Reminder.Platform;

namespace Reminder.App;

/// <summary>Registers the application's own services and view models. Shared by the real app and tests.</summary>
public static class AppComposition
{
    public static IServiceCollection AddReminderApplication(this IServiceCollection s, AppPaths paths)
    {
        s.AddSingleton(paths);
        s.AddSingleton<Func<ReminderDbContext>>(_ => () => new ReminderDbContext(Database.Options(paths.DatabasePath)));
        s.AddSingleton<IReminderRepository, EfReminderRepository>();
        s.AddSingleton<IKeyValueStore, EfKeyValueStore>();
        s.AddSingleton<IApplicationSettingsService, ApplicationSettingsService>();
        s.AddSingleton<IClock, SystemClock>();

        s.AddSingleton<ReminderService>();
        s.AddSingleton<SchedulerStateStore>();
        s.AddSingleton<SchedulerService>();

        s.AddSingleton<IPowerEvents, WindowsPowerEvents>();
        s.AddSingleton<IIdleDetector, WindowsIdleDetector>();
        s.AddSingleton<WindowsTaskbarTheme>();
        s.AddSingleton<IDoNotDisturb, WindowsDoNotDisturb>();
        s.AddSingleton<ISoundPlayer, WindowsSoundPlayer>();
        s.AddSingleton<IHotkeyService, WindowsHotkeyService>();
        s.AddSingleton<WindowsStartupRegistration>(_ => new WindowsStartupRegistration(() => InstallInfo.IsInstalled));
        s.AddSingleton<IStartupRegistration>(p => p.GetRequiredService<WindowsStartupRegistration>());

        s.AddSingleton<IAppUpdateService, VelopackUpdateService>();
        s.AddSingleton<UpdateCoordinator>();

        s.AddSingleton<UpdateViewModel>();
        s.AddSingleton<MainViewModel>();
        return s;
    }
}
