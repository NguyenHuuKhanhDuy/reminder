using Avalonia;
using Reminder.App.Services;
using Velopack;

namespace Reminder.App;

internal static class Program
{
    public static SingleInstance? Instance { get; private set; }
    public static StartupCommand InitialCommand { get; private set; }

    [STAThread]
    public static int Main(string[] args)
    {
        // Must run first: handles install/update/uninstall hooks and exits quickly when Velopack launched us for one.
        VelopackApp.Build().Run();

        InitialCommand = StartupCommands.Parse(args);

        // Debug builds get their own scope so running from the IDE never swallows a launch of the installed app.
        var scope = Environment.GetEnvironmentVariable("REMINDER_INSTANCE_SCOPE");
#if DEBUG
        scope ??= "debug-" + Environment.UserName;
#endif
        Instance = SingleInstance.Acquire(scope);
        if (!Instance.IsFirst)
        {
            Instance.SendToRunning(InitialCommand == StartupCommand.Background ? StartupCommand.Background : InitialCommand);
            Instance.Dispose();
            return 0;
        }

        try
        {
            return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        }
        finally
        {
            Instance.Dispose();
        }
    }

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
            .LogToTrace();
}
