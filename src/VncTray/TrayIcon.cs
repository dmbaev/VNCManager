using System.ComponentModel;
using System.Runtime.InteropServices;
using VncTray.Core;

namespace VncTray;

internal sealed class TrayIcon : IDisposable
{
    private readonly uint callbackMessage = RegisterWindowMessage("VncTray.NotificationIcon.Callback");
    private readonly nint window;
    private readonly SubclassProc procedure;
    private readonly uint taskbarCreated = RegisterWindowMessage("TaskbarCreated");
    private readonly Action<Action> run;
    private long lastMenuRequestTicks;
    private TrayMenuWindow? menuWindow;
    private NotifyIconData data;
    private readonly Dictionary<string, nint> icons = [];
    private string? criticalError;
    private string? updateVersion;
    public string? UpdateVersion => updateVersion;
    public bool Installing { get; set; }
    public ScanResult Result { get; set; } = new([], [], 0);
    public string Status { get; set; } = Loc.Get("LoadingConnections");
    public Action<string>? OpenFile { get; set; }
    public Action? Refresh { get; set; }
    public Action? Settings { get; set; }
    public Action? Exit { get; set; }
    public Func<IReadOnlyList<string>> FavoritePaths { get; set; } = static () => [];
    public Func<IReadOnlyList<string>> RecentPaths { get; set; } = static () => [];
    public Action<string>? AddFavorite { get; set; }
    public Action<string>? RemoveFavorite { get; set; }
    public Action<string>? RemoveRecent { get; set; }

    public TrayIcon(Action<Action> run)
    {
        this.run = run;
        window = CreateWindowEx(0x80, "STATIC", "VNC Manager tray", 0x80000000,
            -32000, -32000, 1, 1, 0, 0, 0, 0);
        if (window == 0) throw new Win32Exception();
        procedure = WindowProc;
        if (!SetWindowSubclass(window, procedure, 1, 0))
        {
            DestroyWindow(window);
            throw new Win32Exception();
        }
        data = new NotifyIconData
        {
            Size = (uint)Marshal.SizeOf<NotifyIconData>(), Window = window, Id = 1,
            Flags = 1 | 2 | 4, CallbackMessage = callbackMessage,
            Icon = SelectIcon(), Tip = "VNC Manager", Info = "", InfoTitle = ""
        };
        if (!Shell_NotifyIcon(0, ref data))
        {
            RemoveWindowSubclass(window, procedure, 1);
            DestroyWindow(window);
            foreach (var icon in icons.Values) DestroyIcon(icon);
            throw new Win32Exception(Loc.Get("TrayCreateFailed"));
        }
    }

    private nint WindowProc(nint hwnd, uint message, nuint wParam, nint lParam, nuint id, nuint reference)
    {
        if (message == taskbarCreated)
        {
            data.Icon = SelectIcon();
            Shell_NotifyIcon(0, ref data);
        }
        if (message is 0x1A or 0x31A or 0x7E or 0x2E0) run(() => SetCriticalError(criticalError));
        if (message == callbackMessage)
        {
            if ((uint)lParam is 0x205 or 0x7B)
            {
                var now = Environment.TickCount64;
                if (now - lastMenuRequestTicks >= 150)
                {
                    lastMenuRequestTicks = now;
                    run(ShowMenu);
                }
            }
            else if ((uint)lParam is 0x202 or 0x203 or 0x400 or 0x401) run(() => Settings?.Invoke());
            return 0;
        }
        return DefSubclassProc(hwnd, message, wParam, lParam);
    }

    internal void ShowMenu()
    {
        menuWindow ??= new TrayMenuWindow(run, IsRightClickOnIcon);
        if (menuWindow.IsVisible)
        {
            menuWindow.Hide();
            return;
        }
        GetCursorPos(out var point);
        menuWindow.Show(this, point.X, point.Y);
    }
    public void Dispose()
    {
        menuWindow?.Dispose();
        Shell_NotifyIcon(2, ref data);
        RemoveWindowSubclass(window, procedure, 1);
        DestroyWindow(window);
        foreach (var icon in icons.Values) DestroyIcon(icon);
        icons.Clear();
    }

    private bool IsRightClickOnIcon()
    {
        if ((GetAsyncKeyState(2) & 0x8000) == 0 || !GetCursorPos(out var point)) return false;
        var identifier = new NotifyIconIdentifier { Size = (uint)Marshal.SizeOf<NotifyIconIdentifier>(), Window = window, Id = 1 };
        return Shell_NotifyIconGetRect(ref identifier, out var rect) == 0 &&
            point.X >= rect.Left && point.X < rect.Right && point.Y >= rect.Top && point.Y < rect.Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NotifyIconIdentifier { public uint Size; public nint Window; public uint Id; public Guid Guid; }
    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect { public int Left, Top, Right, Bottom; }
    [DllImport("shell32.dll")] private static extern int Shell_NotifyIconGetRect(ref NotifyIconIdentifier identifier, out NativeRect rect);
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);

    public void SetCriticalError(string? error)
    {
        criticalError = error;
        UpdateAppearance();
    }

    public void SetUpdateAvailable(string? version)
    {
        updateVersion = version;
        UpdateAppearance();
    }

    public void NotifyUpdate(string version)
    {
        data.Flags |= 0x10;
        data.InfoTitle = Loc.Get("UpdateAvailableTitle");
        data.Info = Loc.Format("UpdateAvailableBody", version);
        data.InfoFlags = 1 | 0x10;
        data.TimeoutOrVersion = 10000;
        Shell_NotifyIcon(1, ref data);
        data.Flags &= ~0x10u;
    }

    public void RefreshAppearance() => UpdateAppearance();

    private void UpdateAppearance()
    {
        data.Icon = SelectIcon();
        var tip = criticalError is not null ? Loc.Format("TrayTipError", criticalError) :
            updateVersion is not null ? Loc.Format("TrayTipUpdate", updateVersion) : Loc.Get("TrayTipReady");
        data.Tip = tip.Length <= 127 ? tip : tip[..124] + "…";
        if (!Shell_NotifyIcon(1, ref data)) Shell_NotifyIcon(0, ref data);
    }

    private nint SelectIcon()
    {
        var lightTheme = false;
        try
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            lightTheme = key?.GetValue("SystemUsesLightTheme") is int value && value == 1;
        }
        catch (System.Security.SecurityException) { }
        catch (UnauthorizedAccessException) { }
        var name = TrayState.IconName(criticalError is not null, updateVersion is not null, lightTheme);
        var taskbar = FindWindow("Shell_TrayWnd", null);
        var dpi = GetDpiForWindow(taskbar == 0 ? window : taskbar);
        var size = Math.Max(16, GetSystemMetricsForDpi(49, dpi == 0 ? 96u : dpi));
        var cacheKey = $"{name}:{size}";
        if (icons.TryGetValue(cacheKey, out var cached)) return cached;
        var icon = LoadImage(0, Path.Combine(AppContext.BaseDirectory, "Assets", name + ".ico"), 1, size, size, 0x10);
        if (icon == 0) throw new Win32Exception(System.Runtime.InteropServices.Marshal.GetLastWin32Error(), Loc.Format("IconLoadFailed", name));
        icons[cacheKey] = icon;
        return icon;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NotifyIconData
    {
        public uint Size; public nint Window; public uint Id; public uint Flags;
        public uint CallbackMessage; public nint Icon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Tip;
        public uint State; public uint StateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string Info;
        public uint TimeoutOrVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string InfoTitle;
        public uint InfoFlags; public Guid Guid; public nint BalloonIcon;
    }
    [StructLayout(LayoutKind.Sequential)] private struct Point { public int X; public int Y; }
    private delegate nint SubclassProc(nint hwnd, uint message, nuint wParam, nint lParam, nuint id, nuint reference);
    [DllImport("comctl32.dll")] private static extern bool SetWindowSubclass(nint hwnd, SubclassProc callback, nuint id, nuint data);
    [DllImport("comctl32.dll")] private static extern bool RemoveWindowSubclass(nint hwnd, SubclassProc callback, nuint id);
    [DllImport("comctl32.dll")] private static extern nint DefSubclassProc(nint hwnd, uint msg, nuint wParam, nint lParam);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern bool Shell_NotifyIcon(uint message, ref NotifyIconData data);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern uint RegisterWindowMessage(string name);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern nint LoadImage(nint instance, string name, uint type, int width, int height, uint flags);
    [DllImport("user32.dll")] private static extern bool DestroyIcon(nint icon);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern nint FindWindow(string className, string? title);
    [DllImport("user32.dll")] private static extern uint GetDpiForWindow(nint hwnd);
    [DllImport("user32.dll")] private static extern int GetSystemMetricsForDpi(int index, uint dpi);
    [DllImport("user32.dll")] private static extern bool GetCursorPos(out Point point);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern nint CreateWindowEx(uint exStyle, string className, string title, uint style, int x, int y, int width, int height, nint parent, nint menu, nint instance, nint parameter);
    [DllImport("user32.dll")] private static extern bool DestroyWindow(nint hwnd);
}
