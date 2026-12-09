using System.Runtime.InteropServices;
using Microsoft.Win32;
using Reminder.Core.Common;
using Reminder.Core.Interfaces;

namespace Reminder.Platform;

/// <summary>A per-user value under HKCU\...\Run that launches the app hidden (<c>--background</c>).</summary>
public sealed class WindowsStartupRegistration : IStartupRegistration
{
    public const string DefaultKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    public const string ValueName = "Reminder";
    public const string BackgroundArgument = "--background";

    private readonly string _keyPath;
    private readonly Func<string?> _exePath;
    private readonly Func<bool> _isInstalled;

    public WindowsStartupRegistration(Func<bool> isInstalled) : this(DefaultKeyPath, () => Environment.ProcessPath, isInstalled) { }

    /// <summary>Test seam: a different registry key and executable path.</summary>
    public WindowsStartupRegistration(string keyPath, Func<string?> exePath, Func<bool> isInstalled)
    { _keyPath = keyPath; _exePath = exePath; _isInstalled = isInstalled; }

    /// <summary>Only installed builds may register themselves, so dev builds never end up in the user's startup list.</summary>
    public bool IsSupported => OperatingSystem.IsWindows() && _isInstalled();

    public static string CommandFor(string exePath) => $"\"{exePath}\" {BackgroundArgument}";

    public bool IsEnabled
    {
        get
        {
            if (!OperatingSystem.IsWindows()) return false;
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(_keyPath);
                return key?.GetValue(ValueName) is string v && !string.IsNullOrWhiteSpace(v);
            }
            catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException) { return false; }
        }
    }

    public Result Set(bool enabled)
    {
        if (!IsSupported) return Result.Fail(ErrorCode.Unsupported, "Starting with Windows is only available in the installed version.");
        try
        {
            if (enabled)
            {
                var exe = _exePath();
                if (string.IsNullOrWhiteSpace(exe)) return Result.Fail(ErrorCode.Failed, "Reminders could not find its own program file.");
                using var key = Registry.CurrentUser.CreateSubKey(_keyPath, writable: true);
                key.SetValue(ValueName, CommandFor(exe), RegistryValueKind.String);
            }
            else
            {
                using var key = Registry.CurrentUser.OpenSubKey(_keyPath, writable: true);
                key?.DeleteValue(ValueName, throwOnMissingValue: false);
            }
            return Result.Ok();
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            return Result.Fail(ErrorCode.Failed, "Windows did not allow changing the startup setting. It may be restricted on this computer.");
        }
    }

    /// <summary>Rewrites the value when the install location changed (for example after an update moved the app).</summary>
    public void Refresh()
    {
        if (IsSupported && IsEnabled) Set(true);
    }
}

/// <summary>Wake from sleep and system clock changes.</summary>
public sealed class WindowsPowerEvents : IPowerEvents
{
    public event EventHandler? ResumedOrClockChanged;

    public WindowsPowerEvents()
    {
        if (!OperatingSystem.IsWindows()) return;
        SystemEvents.PowerModeChanged += (_, e) => { if (e.Mode == PowerModes.Resume) ResumedOrClockChanged?.Invoke(this, EventArgs.Empty); };
        SystemEvents.TimeChanged += (_, _) => ResumedOrClockChanged?.Invoke(this, EventArgs.Empty);
    }
}

/// <summary>Whether the taskbar (and so the tray) is light or dark; it decides between the white and the dark tray icon.</summary>
public sealed class WindowsTaskbarTheme
{
    public event EventHandler? Changed;

    public WindowsTaskbarTheme()
    {
        if (OperatingSystem.IsWindows())
            SystemEvents.UserPreferenceChanged += (_, e) => { if (e.Category is UserPreferenceCategory.General or UserPreferenceCategory.Color) Changed?.Invoke(this, EventArgs.Empty); };
    }

    /// <summary>True when the taskbar is light (use the dark icon). Defaults to dark, the Windows default for the taskbar.</summary>
    public bool IsLight
    {
        get
        {
            if (!OperatingSystem.IsWindows()) return false;
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
                return key?.GetValue("SystemUsesLightTheme") is int v && v == 1;
            }
            catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException) { return false; }
        }
    }
}

/// <summary>User input idle time through GetLastInputInfo.</summary>
public sealed class WindowsIdleDetector : IIdleDetector
{
    [StructLayout(LayoutKind.Sequential)]
    private struct LASTINPUTINFO { public uint cbSize; public uint dwTime; }

    [DllImport("user32.dll")] private static extern bool GetLastInputInfo(ref LASTINPUTINFO plii);

    public TimeSpan IdleFor
    {
        get
        {
            if (!OperatingSystem.IsWindows()) return TimeSpan.MaxValue;
            var info = new LASTINPUTINFO { cbSize = (uint)Marshal.SizeOf<LASTINPUTINFO>() };
            if (!GetLastInputInfo(ref info)) return TimeSpan.MaxValue;
            var idle = unchecked((uint)Environment.TickCount - info.dwTime);
            return TimeSpan.FromMilliseconds(idle);
        }
    }
}

/// <summary>Windows "Do not disturb" / Focus assist, through SHQueryUserNotificationState (quiet time or presentation mode).</summary>
public sealed class WindowsDoNotDisturb : IDoNotDisturb
{
    [DllImport("shell32.dll")] private static extern int SHQueryUserNotificationState(out int state);

    public bool IsActive
    {
        get
        {
            if (!OperatingSystem.IsWindows()) return false;
            try { return SHQueryUserNotificationState(out var s) == 0 && s is 4 or 6; }
            catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException) { return false; }
        }
    }
}

public static class WindowsCursor
{
    [StructLayout(LayoutKind.Sequential)] private struct POINT { public int X, Y; }
    [DllImport("user32.dll")] private static extern bool GetCursorPos(out POINT p);

    /// <summary>Cursor position in physical pixels, or null.</summary>
    public static (int X, int Y)? Position()
    {
        if (!OperatingSystem.IsWindows()) return null;
        return GetCursorPos(out var p) ? (p.X, p.Y) : null;
    }
}

/// <summary>
/// Global Ctrl+Alt+R through RegisterHotKey on a dedicated thread that owns a message-only window and its message loop.
/// </summary>
public sealed class WindowsHotkeyService : IHotkeyService
{
    private const int WM_HOTKEY = 0x0312, WM_QUIT = 0x0012, HOTKEY_ID = 0x5252;
    private const uint MOD_ALT = 0x1, MOD_CONTROL = 0x2, MOD_NOREPEAT = 0x4000, VK_R = 0x52;
    private static readonly IntPtr HWND_MESSAGE = new(-3);

    private delegate IntPtr WndProc(IntPtr h, uint msg, IntPtr w, IntPtr l);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WNDCLASS
    {
        public uint style; public WndProc lpfnWndProc; public int cbClsExtra, cbWndExtra;
        public IntPtr hInstance, hIcon, hCursor, hbrBackground;
        public string? lpszMenuName; public string lpszClassName;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MSG { public IntPtr hwnd; public uint message; public IntPtr wParam, lParam; public uint time; public int x, y; }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern ushort RegisterClassW(ref WNDCLASS c);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr CreateWindowExW(uint ex, string cls, string name, uint style, int x, int y, int w, int h, IntPtr parent, IntPtr menu, IntPtr inst, IntPtr param);
    [DllImport("user32.dll")] private static extern IntPtr DefWindowProcW(IntPtr h, uint m, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] private static extern bool RegisterHotKey(IntPtr h, int id, uint mods, uint vk);
    [DllImport("user32.dll")] private static extern bool UnregisterHotKey(IntPtr h, int id);
    [DllImport("user32.dll")] private static extern int GetMessageW(out MSG m, IntPtr h, uint min, uint max);
    [DllImport("user32.dll")] private static extern bool TranslateMessage(ref MSG m);
    [DllImport("user32.dll")] private static extern IntPtr DispatchMessageW(ref MSG m);
    [DllImport("user32.dll")] private static extern bool DestroyWindow(IntPtr h);
    [DllImport("user32.dll")] private static extern bool PostThreadMessageW(uint thread, uint msg, IntPtr w, IntPtr l);
    [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr GetModuleHandleW(string? name);

    private Thread? _thread;
    private uint _threadId;
    private Action? _onPressed;
    private WndProc? _proc; // kept alive for the window's lifetime

    public bool IsRegistered { get; private set; }

    public bool Register(Action onPressed)
    {
        if (!OperatingSystem.IsWindows() || _thread is not null) return IsRegistered;
        _onPressed = onPressed;
        var ready = new ManualResetEventSlim();
        _thread = new Thread(() => Loop(ready)) { IsBackground = true, Name = "HotkeyLoop" };
        _thread.SetApartmentState(ApartmentState.STA);
        _thread.Start();
        ready.Wait(TimeSpan.FromSeconds(3));
        return IsRegistered;
    }

    private void Loop(ManualResetEventSlim ready)
    {
        _threadId = GetCurrentThreadId();
        IntPtr hwnd = IntPtr.Zero;
        try
        {
            _proc = (h, m, w, l) =>
            {
                if (m == WM_HOTKEY && w.ToInt32() == HOTKEY_ID) { try { _onPressed?.Invoke(); } catch { } return IntPtr.Zero; }
                return DefWindowProcW(h, m, w, l);
            };
            var cls = "ReminderHotkeyWindow";
            var wc = new WNDCLASS { lpfnWndProc = _proc, hInstance = GetModuleHandleW(null), lpszClassName = cls };
            RegisterClassW(ref wc);
            hwnd = CreateWindowExW(0, cls, "", 0, 0, 0, 0, 0, HWND_MESSAGE, IntPtr.Zero, wc.hInstance, IntPtr.Zero);
            IsRegistered = hwnd != IntPtr.Zero && RegisterHotKey(hwnd, HOTKEY_ID, MOD_CONTROL | MOD_ALT | MOD_NOREPEAT, VK_R);
        }
        finally { ready.Set(); }

        if (IsRegistered)
        {
            while (GetMessageW(out var msg, IntPtr.Zero, 0, 0) > 0) { TranslateMessage(ref msg); DispatchMessageW(ref msg); }
            UnregisterHotKey(hwnd, HOTKEY_ID);
        }
        if (hwnd != IntPtr.Zero) DestroyWindow(hwnd);
    }

    public void Dispose()
    {
        if (_thread is not null && _threadId != 0) PostThreadMessageW(_threadId, WM_QUIT, IntPtr.Zero, IntPtr.Zero);
        IsRegistered = false;
    }
}
