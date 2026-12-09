namespace VncTray;

internal static class Installation
{
    public static string Root => Directory.GetParent(AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar))!.FullName;
    public static string Launcher => Path.Combine(Root, "VNC Manager.exe");
    public static bool CanUpdate => Path.GetFileName(AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar))
        .Equals("app", StringComparison.OrdinalIgnoreCase) && File.Exists(Launcher);
    public static string StartupPath => CanUpdate ? Launcher : Environment.ProcessPath!;

    public static void ReportReady()
    {
        var args = Environment.GetCommandLineArgs();
        var index = Array.IndexOf(args, "--update-ready");
        if (index < 0 || index + 1 >= args.Length || !CanUpdate) return;
        var path = Path.GetFullPath(args[index + 1]);
        var name = Path.GetFileName(path);
        if (!string.Equals(Path.GetDirectoryName(path), Root, StringComparison.OrdinalIgnoreCase) || !name.StartsWith(".update-ready-", StringComparison.Ordinal) ||
            !Guid.TryParseExact(name[14..], "N", out _)) return;
        File.WriteAllText(path, Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }
}
