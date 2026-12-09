namespace VncTray.Core;

public static class ConnectionNames
{
    public static string DisplayName(string path) => Path.GetFileNameWithoutExtension(path);

    public static string Tooltip(string path)
    {
        var file = Path.GetFileName(path);
        var extension = Path.GetExtension(path);
        return string.IsNullOrEmpty(extension) ? file : $"{file} ({extension})";
    }
}
