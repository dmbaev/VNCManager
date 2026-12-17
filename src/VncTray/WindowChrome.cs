using System.Runtime.InteropServices;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace VncTray;

internal static class WindowChrome
{
    private const int DwmwaUseImmersiveDarkMode = 20;
    private static readonly SolidColorBrush DarkRoot = new(Color.FromArgb(214, 16, 16, 16));
    private static readonly SolidColorBrush DarkTrayMenu = new(Color.FromArgb(255, 16, 16, 16));

    public static Brush TrayMenuSurface(FrameworkElement? themeSource = null)
    {
        var dark = themeSource?.ActualTheme == ElementTheme.Dark || themeSource is null && IsSystemDark();
        return dark ? DarkTrayMenu : (Brush)Application.Current.Resources["LayerFillColorDefaultBrush"];
    }

    public static void Apply(Window window)
    {
        ApplyTitleBar(window);
        ApplyRoot(window);
        if (window.Content is FrameworkElement root)
            root.ActualThemeChanged += (_, _) =>
            {
                ApplyTitleBar(window);
                ApplyRoot(window);
            };
    }

    private static void ApplyTitleBar(Window window)
    {
        var dark = IsDark(window);
        var titleBar = window.AppWindow.TitleBar;
        titleBar.PreferredTheme = dark ? TitleBarTheme.Dark : TitleBarTheme.Light;
        if (AppWindowTitleBar.IsCustomizationSupported())
        {
            if (dark)
            {
                var caption = Color.FromArgb(255, 22, 22, 22);
                var captionText = Color.FromArgb(255, 243, 243, 243);
                var hover = Color.FromArgb(255, 40, 40, 40);
                var pressed = Color.FromArgb(255, 52, 52, 52);
                titleBar.BackgroundColor = caption;
                titleBar.ForegroundColor = captionText;
                titleBar.InactiveBackgroundColor = caption;
                titleBar.InactiveForegroundColor = Color.FromArgb(255, 160, 160, 160);
                titleBar.ButtonBackgroundColor = caption;
                titleBar.ButtonForegroundColor = captionText;
                titleBar.ButtonHoverBackgroundColor = hover;
                titleBar.ButtonHoverForegroundColor = captionText;
                titleBar.ButtonPressedBackgroundColor = pressed;
                titleBar.ButtonPressedForegroundColor = captionText;
                titleBar.ButtonInactiveBackgroundColor = caption;
                titleBar.ButtonInactiveForegroundColor = Color.FromArgb(255, 160, 160, 160);
            }
            else
            {
                titleBar.BackgroundColor = null;
                titleBar.ForegroundColor = null;
                titleBar.InactiveBackgroundColor = null;
                titleBar.InactiveForegroundColor = null;
                titleBar.ButtonBackgroundColor = null;
                titleBar.ButtonForegroundColor = null;
                titleBar.ButtonHoverBackgroundColor = null;
                titleBar.ButtonHoverForegroundColor = null;
                titleBar.ButtonPressedBackgroundColor = null;
                titleBar.ButtonPressedForegroundColor = null;
                titleBar.ButtonInactiveBackgroundColor = null;
                titleBar.ButtonInactiveForegroundColor = null;
            }
        }

        var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(window);
        var immersiveDark = dark ? 1 : 0;
        DwmSetWindowAttribute(hwnd, DwmwaUseImmersiveDarkMode, ref immersiveDark, sizeof(int));
    }

    private static void ApplyRoot(Window window)
    {
        var fill = IsDark(window) ? DarkRoot : null;
        switch (window.Content)
        {
            case Panel panel:
                panel.Background = fill;
                break;
            case Border border:
                border.Background = TrayMenuSurface(border);
                break;
        }
    }

    private static bool IsDark(Window window)
    {
        if (window.Content is FrameworkElement root)
            return root.ActualTheme == ElementTheme.Dark;
        try
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("AppsUseLightTheme") is not int value || value == 0;
        }
        catch (System.Security.SecurityException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
    }

    private static bool IsSystemDark()
    {
        try
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("AppsUseLightTheme") is not int value || value == 0;
        }
        catch (System.Security.SecurityException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(nint hwnd, int attribute, ref int value, int size);
}
