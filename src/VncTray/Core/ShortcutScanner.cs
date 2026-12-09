namespace VncTray.Core;

public sealed record ShortcutEntry(string Name, string Path, IReadOnlyList<ShortcutEntry>? Children = null);
public sealed record ScanResult(IReadOnlyList<ShortcutEntry> Entries, IReadOnlyList<string> Warnings, int Count, string? CriticalError = null, bool AccessDenied = false);

public static class ShortcutScanner
{
    public static ScanResult Scan(Settings settings, CancellationToken cancellation = default)
    {
        settings = settings.Validated();
        var warnings = new List<string>();
        var count = 0;
        string? criticalError = null;
        var accessDenied = false;
        var extensions = new HashSet<string>(settings.FileExtensions, StringComparer.OrdinalIgnoreCase);
        var excluded = new HashSet<string>(settings.ExcludedFolders, StringComparer.OrdinalIgnoreCase);
        IReadOnlyList<ShortcutEntry> ReadFolder(string folder, int depth)
        {
            cancellation.ThrowIfCancellationRequested();
            var entries = new List<ShortcutEntry>();
            try
            {
                foreach (var path in Directory.EnumerateFileSystemEntries(folder))
                {
                    cancellation.ThrowIfCancellationRequested();
                    try
                    {
                        var attributes = File.GetAttributes(path);
                        if ((attributes & FileAttributes.Directory) != 0)
                        {
                            if (excluded.Contains(Path.GetFileName(path))) continue;
                            // Junctions and symbolic directories may create cycles or escape the chosen tree.
                            if (!settings.IncludeSubfolders || (attributes & FileAttributes.ReparsePoint) != 0) continue;
                            if (depth >= 16) { warnings.Add(Loc.Format("ErrDeepFolder", path)); continue; }
                            var children = ReadFolder(path, depth + 1);
                            if (children.Count > 0) entries.Add(new(Path.GetFileName(path), path, children));
                        }
                        else if (extensions.Contains(Path.GetExtension(path)))
                        {
                            entries.Add(new(ConnectionNames.DisplayName(path), path));
                            count++;
                        }
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    { warnings.Add($"{path}: {ex.Message}"); accessDenied |= AccessErrors.IsPermissionDenied(ex); }
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                var message = $"{folder}: {ex.Message}";
                warnings.Add(message);
                accessDenied |= AccessErrors.IsPermissionDenied(ex);
                if (depth == 0) criticalError = message;
            }
            return entries.OrderBy(x => x.Children is null).ThenBy(x => x.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();
        }
        var result = ReadFolder(settings.ShortcutsFolder, 0);
        return new(result, warnings, count, criticalError, accessDenied);
    }
}
