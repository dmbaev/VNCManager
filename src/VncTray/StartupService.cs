using Microsoft.Win32;

namespace VncTray;

internal static class StartupService
{
    private const string Key = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string Name = "VncTray";
    public static void Apply(bool enabled)
    {
        if (enabled)
        {
            using var key = Registry.CurrentUser.CreateSubKey(Key, true);
            key.SetValue(Name, $"\"{Installation.StartupPath}\"", RegistryValueKind.String);
        }
        else
        {
            using var key = Registry.CurrentUser.OpenSubKey(Key, true);
            key?.DeleteValue(Name, false);
        }
    }
}
