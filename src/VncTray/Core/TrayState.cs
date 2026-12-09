namespace VncTray.Core;

public static class TrayState
{
    public static string IconName(bool criticalError, bool updateAvailable, bool lightTheme) =>
        criticalError ? "tray-error" : updateAvailable ? "tray-update" : lightTheme ? "tray-dark" : "tray-light";
}
