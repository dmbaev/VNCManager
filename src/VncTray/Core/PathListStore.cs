using System.Text.Json;

namespace VncTray.Core;

public sealed class PathListStore(string path, int maxCount = int.MaxValue)
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true
    };

    public string FilePath { get; } = path;
    public int MaxCount { get; } = maxCount <= 0 ? int.MaxValue : maxCount;

    public IReadOnlyList<string> Load()
    {
        if (!File.Exists(FilePath)) return [];
        var text = File.ReadAllText(FilePath);
        var paths = JsonSerializer.Deserialize<string[]>(text, Options)
            ?? throw new InvalidDataException(Loc.Get("ErrPathListObject"));
        return Normalize(paths);
    }

    public void Save(IEnumerable<string> paths)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        var temporary = FilePath + ".tmp";
        try
        {
            File.WriteAllText(temporary, JsonSerializer.Serialize(Normalize(paths), Options));
            File.Move(temporary, FilePath, true);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }

    public IReadOnlyList<string> Add(string path)
    {
        path = RequirePath(path);
        var list = Load().Where(x => !PathsEqual(x, path)).Prepend(path).Take(MaxCount).ToArray();
        Save(list);
        return list;
    }

    public IReadOnlyList<string> Remove(string path)
    {
        path = RequirePath(path);
        var list = Load().Where(x => !PathsEqual(x, path)).ToArray();
        Save(list);
        return list;
    }

    public bool Contains(string path)
    {
        path = RequirePath(path);
        return Load().Any(x => PathsEqual(x, path));
    }

    public IReadOnlyList<string> Record(string path)
    {
        path = RequirePath(path);
        var list = Load().Where(x => !PathsEqual(x, path)).Prepend(path).Take(MaxCount).ToArray();
        Save(list);
        return list;
    }

    private string[] Normalize(IEnumerable<string?> paths) =>
        paths.Where(x => !string.IsNullOrWhiteSpace(x))
            .Select(x => Path.GetFullPath(Environment.ExpandEnvironmentVariables(x!.Trim())))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(MaxCount)
            .ToArray();

    private static string RequirePath(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) throw new InvalidDataException(Loc.Get("ErrPathRequired"));
        var expanded = Environment.ExpandEnvironmentVariables(path.Trim());
        if (!Path.IsPathFullyQualified(expanded)) throw new InvalidDataException(Loc.Get("ErrPathMustBeAbsolute"));
        return Path.GetFullPath(expanded);
    }

    private static bool PathsEqual(string left, string right) =>
        string.Equals(left, right, StringComparison.OrdinalIgnoreCase);
}
