using System.Diagnostics;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;

namespace VncTray.Core;

public sealed record UpdateManifest(string Version, string Package, string Sha256, string? Notes = null, DateTimeOffset? PublishedAt = null);
public sealed record AvailableUpdate(UpdateManifest Manifest, string PackagePath)
{
    public string DisplayVersion => AppVersion.Format(AppVersion.Parse(Manifest.Version));
}

public static class Updates
{
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };
    private const long MaximumExpandedSize = 4L * 1024 * 1024 * 1024;

    public static string Folder(Settings settings) => Path.Combine(settings.ShortcutsFolder, settings.UpdateFolderName);

    public static IReadOnlyList<UpdateManifest> History(Settings settings)
    {
        var folder = Folder(settings);
        List<UpdateManifest> releases;
        try
        {
            releases = JsonSerializer.Deserialize<List<UpdateManifest>>(File.ReadAllText(Path.Combine(folder, "releases.json")), JsonOptions)
                ?? throw new InvalidDataException("Пустая история обновлений.");
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            try
            {
                var legacy = JsonSerializer.Deserialize<UpdateManifest>(File.ReadAllText(Path.Combine(folder, "version.json")), JsonOptions)
                    ?? throw new InvalidDataException("Пустой файл версии обновления.");
                releases = [legacy];
            }
            catch (Exception missing) when (missing is FileNotFoundException or DirectoryNotFoundException) { return []; }
        }
        if (releases.Any(x => x is null)) throw new InvalidDataException("Некорректная запись истории обновлений.");
        var ordered = releases.OrderByDescending(x => AppVersion.Parse(x.Version)).ToList();
        if (ordered.Select(x => AppVersion.Parse(x.Version)).Distinct().Count() != ordered.Count)
            throw new InvalidDataException("В истории повторяются версии.");
        return ordered;
    }

    public static AvailableUpdate? Check(Settings settings, Version current)
    {
        var folder = Folder(settings);
        if (Directory.Exists(settings.ShortcutsFolder) && !Directory.Exists(folder))
        {
            try { Directory.CreateDirectory(folder); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* Read-only clients need not create the feed. */ }
        }
        var manifest = History(settings).FirstOrDefault();
        if (manifest is null) return null;
        var version = AppVersion.Parse(manifest.Version);
        if (version <= AppVersion.Parse(current.ToString())) return null;
        if (string.IsNullOrWhiteSpace(manifest.Package) || Path.GetFileName(manifest.Package) != manifest.Package ||
            manifest.Package.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || !manifest.Package.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("В package требуется имя ZIP-файла без пути.");
        if (manifest.Sha256 is null || manifest.Sha256.Length != 64 || !manifest.Sha256.All(Uri.IsHexDigit))
            throw new InvalidDataException("В version.json отсутствует корректная SHA-256.");
        var package = Path.Combine(folder, manifest.Package);
        using var stream = File.OpenRead(package); // A manifest without a readable package is not an available update.
        return new(manifest, package);
    }

    public static async Task<string> PrepareAsync(AvailableUpdate update, string installRoot, CancellationToken cancellation)
    {
        installRoot = Path.GetFullPath(installRoot);
        var stage = Path.Combine(installRoot, ".update-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(stage);
        try
        {
            var localZip = Path.Combine(stage, "package.zip");
            await using (var input = new FileStream(update.PackagePath, FileMode.Open, FileAccess.Read, FileShare.Read,
                81920, FileOptions.Asynchronous | FileOptions.SequentialScan))
            await using (var output = new FileStream(localZip, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                81920, FileOptions.Asynchronous))
                await input.CopyToAsync(output, cancellation);
            await using (var input = File.OpenRead(localZip))
            {
                var actual = Convert.ToHexString(await SHA256.HashDataAsync(input, cancellation));
                if (!actual.Equals(update.Manifest.Sha256, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("Контрольная сумма обновления не совпадает. Текущая версия не изменена.");
            }
            ExtractChecked(localZip, stage, cancellation);
            ValidatePayload(Path.Combine(stage, "app"), update.Manifest.Version);
            File.Delete(localZip);
            return stage;
        }
        catch
        {
            // stage is always a new, owned direct child of installRoot; extraction rejects links and escaping paths.
            Directory.Delete(stage, recursive: true);
            throw;
        }
    }

    public static void ExtractChecked(string zipPath, string stage, CancellationToken cancellation = default)
    {
        var root = Path.GetFullPath(stage).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        using var archive = ZipFile.OpenRead(zipPath);
        if (archive.Entries.Count > 20000) throw new InvalidDataException("Слишком много файлов в обновлении.");
        long total = 0;
        foreach (var entry in archive.Entries)
        {
            cancellation.ThrowIfCancellationRequested();
            var name = entry.FullName.Replace('\\', '/');
            var segments = name.TrimEnd('/').Split('/');
            if (segments.Length == 0 || segments[0] != "app" || segments.Any(x => x.Length == 0 || x is "." or ".." ||
                x.EndsWith('.') || x.EndsWith(' ') || x.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) ||
                ((entry.ExternalAttributes >> 16) & 0xF000) == 0xA000 || (entry.ExternalAttributes & 0x400) != 0)
                throw new InvalidDataException("Недопустимый путь/ссылка в ZIP: " + name);
            var target = Path.GetFullPath(Path.Combine(stage, name));
            if (!target.StartsWith(root, StringComparison.OrdinalIgnoreCase) || !paths.Add(target))
                throw new InvalidDataException("Повторяющийся путь или выход за пределы обновления: " + name);
            total = checked(total + entry.Length);
            if (total > MaximumExpandedSize) throw new InvalidDataException("Распакованное обновление превышает 4 ГБ.");
            if (name.EndsWith('/')) { Directory.CreateDirectory(target); continue; }
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            using var input = entry.Open();
            using var output = new FileStream(target, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            var buffer = new byte[81920];
            long written = 0;
            int count;
            while ((count = input.Read(buffer)) > 0)
            {
                cancellation.ThrowIfCancellationRequested();
                written += count;
                if (written > entry.Length) throw new InvalidDataException("Неверный размер файла в ZIP.");
                output.Write(buffer, 0, count);
            }
        }
    }

    public static void ValidatePayload(string app, string expectedVersion)
    {
        foreach (var file in new[] { "VncTray.exe", "VncTray.dll", "VncTray.deps.json", "VncTray.runtimeconfig.json",
            "VncTray.pri", "App.xbf", "hostfxr.dll", "hostpolicy.dll", "coreclr.dll", "Microsoft.UI.Xaml.dll",
            "Assets/app.ico", "Assets/tray-dark.ico", "Assets/tray-light.ico", "Assets/tray-error.ico", "Assets/tray-update.ico" })
            if (!File.Exists(Path.Combine(app, file))) throw new InvalidDataException("В обновлении нет файла " + file);
        var info = FileVersionInfo.GetVersionInfo(Path.Combine(app, "VncTray.exe"));
        var actual = new Version(info.FileMajorPart, info.FileMinorPart, info.FileBuildPart, info.FilePrivatePart);
        if (actual != AppVersion.Parse(expectedVersion))
            throw new InvalidDataException("Версия EXE не совпадает с version.json.");
    }
}
