using System.Text.Json;

namespace VncTray.Core;

public sealed record Settings
{
    public string ShortcutsFolder { get; init; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "VNC Connections");
    public int RefreshIntervalSeconds { get; init; } = 3600;
    public bool IncludeSubfolders { get; init; } = true;
    public string[] FileExtensions { get; init; } = [".lnk", ".vnc", ".rdp"];
    public bool StartWithWindows { get; init; }
    public string UpdateFolderName { get; init; } = "VNCManagerUpdate";
    public string[] ExcludedFolders { get; init; } = ["VNCManagerUpdate", "#recycle"];
    public int UpdateCheckIntervalSeconds { get; init; } = 86400;
    public string Language { get; init; } = Loc.LanguageSystem;

    public Settings Validated()
    {
        if (string.IsNullOrWhiteSpace(ShortcutsFolder)) throw new InvalidDataException(Loc.Get("ErrShortcutsFolderRequired"));
        var folder = Environment.ExpandEnvironmentVariables(ShortcutsFolder.Trim());
        if (!Path.IsPathFullyQualified(folder)) throw new InvalidDataException(Loc.Get("ErrPathAbsolute"));
        folder = Path.GetFullPath(folder);
        if (string.IsNullOrWhiteSpace(UpdateFolderName) || UpdateFolderName is "." or ".." ||
            UpdateFolderName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || UpdateFolderName.EndsWith('.') || UpdateFolderName.EndsWith(' '))
            throw new InvalidDataException(Loc.Get("ErrUpdateFolderName"));
        if (ExcludedFolders is null || ExcludedFolders.Any(x => string.IsNullOrWhiteSpace(x) || x is "." or ".." ||
            x.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || x.EndsWith('.') || x.EndsWith(' ')))
            throw new InvalidDataException(Loc.Get("ErrExcludedFolders"));
        if (UpdateCheckIntervalSeconds != 0 && (UpdateCheckIntervalSeconds < 30 || UpdateCheckIntervalSeconds > 86400))
            throw new InvalidDataException(Loc.Get("ErrUpdateInterval"));
        if (RefreshIntervalSeconds != 0 && (RefreshIntervalSeconds < 5 || RefreshIntervalSeconds > 86400))
            throw new InvalidDataException(Loc.Get("ErrRefreshInterval"));
        if (FileExtensions is null || FileExtensions.Length == 0 || FileExtensions.Any(x =>
            string.IsNullOrWhiteSpace(x) || !x.StartsWith('.') || x.Length < 2 || x.Skip(1).Any(c => !char.IsLetterOrDigit(c))))
            throw new InvalidDataException(Loc.Get("ErrExtensions"));
        return this with
        {
            ShortcutsFolder = folder,
            FileExtensions = FileExtensions.Distinct(StringComparer.OrdinalIgnoreCase).ToArray(),
            ExcludedFolders = ExcludedFolders.Append(UpdateFolderName).Distinct(StringComparer.OrdinalIgnoreCase).ToArray(),
            Language = Loc.NormalizeLanguage(Language)
        };
    }
}

public sealed class SettingsStore(string path)
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase, PropertyNameCaseInsensitive = true };
    public string FilePath { get; } = path;
    public Settings Load()
    {
        var settings = JsonSerializer.Deserialize<Settings>(File.ReadAllText(FilePath), Options)
            ?? throw new InvalidDataException(Loc.Get("ErrSettingsObject"));
        if (string.Equals(settings.UpdateFolderName, "Updates", StringComparison.OrdinalIgnoreCase))
        {
            settings = settings with
            {
                UpdateFolderName = "VNCManagerUpdate",
                ExcludedFolders = (settings.ExcludedFolders ?? []).Append("Updates").ToArray()
            };
            settings = settings.Validated();
            Save(settings);
        }
        return settings.Validated();
    }

    public void Save(Settings settings)
    {
        settings = settings.Validated();
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        var temporary = FilePath + ".tmp";
        try
        {
            File.WriteAllText(temporary, JsonSerializer.Serialize(settings, Options));
            File.Move(temporary, FilePath, true);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }
}
