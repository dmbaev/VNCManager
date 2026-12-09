namespace VncTray.Core;

public static class MenuTree
{
    public static IReadOnlyList<ShortcutEntry> Filter(IReadOnlyList<ShortcutEntry> entries, string? query)
    {
        if (string.IsNullOrWhiteSpace(query)) return entries;
        var needle = query.Trim();
        return entries.Select(entry => FilterEntry(entry, needle)).OfType<ShortcutEntry>().ToArray();
    }

    private static ShortcutEntry? FilterEntry(ShortcutEntry entry, string needle)
    {
        var nameMatches = entry.Name.Contains(needle, StringComparison.OrdinalIgnoreCase);
        if (entry.Children is { } children)
        {
            if (nameMatches) return entry;
            var filtered = children.Select(child => FilterEntry(child, needle)).OfType<ShortcutEntry>().ToArray();
            return filtered.Length > 0 ? entry with { Children = filtered } : null;
        }
        return nameMatches ? entry : null;
    }
}
