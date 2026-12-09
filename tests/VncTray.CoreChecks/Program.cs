using VncTray.Core;

var root = Path.Combine(Path.GetTempPath(), "VncTray-checks-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(root);
var passed = 0;
void Check(bool condition, string name)
{
    if (!condition) throw new Exception("FAIL: " + name);
    Console.WriteLine("PASS: " + name);
    passed++;
}
void Reject(Action action, string name)
{
    try { action(); }
    catch (Exception ex) when (ex is InvalidDataException or System.Text.Json.JsonException)
    { Check(true, name); return; }
    throw new Exception("FAIL: " + name);
}
try
{
    Check(AccessErrors.IsPermissionDenied(new UnauthorizedAccessException()), "access denied requires elevation");
    Check(AccessErrors.IsPermissionDenied(new System.ComponentModel.Win32Exception(740)), "elevation-required Win32 code recognized");
    Check(AccessErrors.IsPermissionDenied(new System.ComponentModel.Win32Exception(5)), "Win32 access denied recognized");
    Check(!AccessErrors.IsPermissionDenied(new System.ComponentModel.Win32Exception(1223)), "UAC cancellation does not trigger another elevation");
    Check(!AccessErrors.IsPermissionDenied(new IOException("locked", unchecked((int)0x80070020))), "sharing violation does not trigger elevation");
    Check(!AccessErrors.IsPermissionDenied(new DirectoryNotFoundException()), "missing directory does not trigger elevation");
    Check(!AccessErrors.IsPermissionDenied(new InvalidDataException("bad checksum")), "invalid package does not trigger elevation");
    Directory.CreateDirectory(Path.Combine(root, "Branch"));
    File.WriteAllText(Path.Combine(root, "alpha.LNK"), "test fixture, never launch");
    File.WriteAllText(Path.Combine(root, "ignore.txt"), "ignored");
    File.WriteAllText(Path.Combine(root, "Branch", "remote.vnc"), "test fixture");
    var settings = new Settings { ShortcutsFolder = root };
    var scan = ShortcutScanner.Scan(settings);
    Check(scan.Count == 2 && scan.Entries[0].Children?.Count == 1, "recursive menu, directory first, case-insensitive extensions");
    Check(scan.Entries.Any(x => x.Name == "alpha") && scan.Entries[0].Children![0].Name == "remote",
        "connection labels omit extensions");
    Check(ConnectionNames.DisplayName(Path.Combine(root, "alpha.LNK")) == "alpha", "display name strips extension");
    Check(ConnectionNames.Tooltip(Path.Combine(root, "remote.vnc")).Contains(".vnc", StringComparison.OrdinalIgnoreCase),
        "tooltip keeps file type");
    var filtered = MenuTree.Filter(scan.Entries, "rem");
    Check(filtered.Count == 1 && filtered[0].Name == "Branch" && filtered[0].Children!.Count == 1 &&
        filtered[0].Children![0].Name == "remote", "menu filter keeps matching leaves and parent folders");
    Check(MenuTree.Filter(scan.Entries, "missing-query").Count == 0, "menu filter hides empty branches");
    Check(MenuTree.Filter(scan.Entries, "Branch").Count == 1 && MenuTree.Filter(scan.Entries, "Branch")[0].Children!.Count == 1,
        "matching folder keeps its children");
    Check(ShortcutScanner.Scan(settings with { IncludeSubfolders = false }).Count == 1, "nonrecursive scan");
    Check(ShortcutScanner.Scan(settings with { ShortcutsFolder = Path.Combine(root, "missing") }).Warnings.Count == 1, "missing folder reported");
    var unavailablePath = Path.Combine(root, "temporarily-offline");
    var unavailableSettings = settings with { ShortcutsFolder = unavailablePath };
    Check(ShortcutScanner.Scan(unavailableSettings).CriticalError is not null, "missing root produces critical status");
    Directory.CreateDirectory(unavailablePath);
    var recovered = ShortcutScanner.Scan(unavailableSettings);
    Check(recovered.CriticalError is null && recovered.Count == 0, "recovered empty root clears critical status");
    Check(ShortcutScanner.Scan(settings with { ShortcutsFolder = Path.Combine(root, "ignore.txt") }).CriticalError is not null, "file instead of folder is critical");
    if (OperatingSystem.IsWindows() && !args.Contains("--skip-acl"))
    {
        var denied = new DirectoryInfo(Path.Combine(root, "denied"));
        denied.Create();
        var acl = System.IO.FileSystemAclExtensions.GetAccessControl(denied);
        var originalAcl = acl.GetSecurityDescriptorBinaryForm();
        try
        {
            var sid = System.Security.Principal.WindowsIdentity.GetCurrent().User!;
            acl.AddAccessRule(new System.Security.AccessControl.FileSystemAccessRule(sid,
                System.Security.AccessControl.FileSystemRights.ListDirectory,
                System.Security.AccessControl.AccessControlType.Deny));
            System.IO.FileSystemAclExtensions.SetAccessControl(denied, acl);
            Check(ShortcutScanner.Scan(settings with { ShortcutsFolder = denied.FullName }).CriticalError is not null,
                "access denied to root produces critical status");
            var partial = ShortcutScanner.Scan(settings);
            Check(partial.CriticalError is null && partial.Warnings.Count > 0 && partial.Count == 2,
                "inaccessible child is a warning and preserves available connections");
        }
        finally
        {
            var restored = new System.Security.AccessControl.DirectorySecurity();
            restored.SetSecurityDescriptorBinaryForm(originalAcl, System.Security.AccessControl.AccessControlSections.Access);
            System.IO.FileSystemAclExtensions.SetAccessControl(denied, restored);
        }
        Check(ShortcutScanner.Scan(settings with { ShortcutsFolder = denied.FullName }).CriticalError is null,
            "restoring access clears critical status");
    }
    var store = new SettingsStore(Path.Combine(root, "config", "settings.json"));
    store.Save(settings with { StartWithWindows = true });
    Check(store.Load().StartWithWindows && store.Load().ShortcutsFolder == root, "JSON roundtrip and startup setting");
    Reject(() => store.Save(settings with { RefreshIntervalSeconds = 1 }), "invalid interval rejected");
    Check(store.Load().StartWithWindows, "invalid save preserves existing configuration");
    var favorites = new PathListStore(Path.Combine(root, "config", "favorites.json"));
    var history = new PathListStore(Path.Combine(root, "config", "history.json"), maxCount: 3);
    var first = Path.Combine(root, "alpha.LNK");
    var second = Path.Combine(root, "Branch", "remote.vnc");
    var third = Path.Combine(root, "third.rdp");
    var fourth = Path.Combine(root, "fourth.vnc");
    favorites.Add(first);
    favorites.Add(second);
    Check(favorites.Load().SequenceEqual(new[] { second, first }, StringComparer.OrdinalIgnoreCase) &&
        favorites.Contains(first) && !favorites.Contains(third), "favorites ordered newest-first and separate from settings");
    favorites.Remove(first);
    Check(favorites.Load().SequenceEqual(new[] { second }, StringComparer.OrdinalIgnoreCase), "favorite removal persists");
    Check(!File.ReadAllText(store.FilePath).Contains("favorites", StringComparison.OrdinalIgnoreCase),
        "favorites stay out of settings.json");
    history.Record(first);
    history.Record(second);
    history.Record(third);
    history.Record(first);
    history.Record(fourth);
    Check(history.Load().SequenceEqual(new[] { fourth, first, third }, StringComparer.OrdinalIgnoreCase),
        "history moves duplicates to top and respects cap");
    history.Remove(first);
    Check(history.Load().SequenceEqual(new[] { fourth, third }, StringComparer.OrdinalIgnoreCase),
        "history entry can be removed");
    Check(File.Exists(favorites.FilePath) && File.Exists(history.FilePath), "favorites.json and history.json written beside settings");
    Check(ShortcutScanner.Scan(settings with { ExcludedFolders = ["bRaNcH"] }).Count == 1, "excluded names are case insensitive");
    Directory.CreateDirectory(Path.Combine(root,"Branch","Hidden"));
    File.WriteAllText(Path.Combine(root,"Branch","Hidden","nested.vnc"), "fixture");
    Check(ShortcutScanner.Scan(settings with { ExcludedFolders = ["Hidden"] }).Count == 2, "excluded folder skipped at nested depth");
    File.Delete(Path.Combine(root,"Branch","Hidden","nested.vnc"));
    Check((settings with { ExcludedFolders = [] }).Validated().ExcludedFolders.Contains("VNCManagerUpdate"), "update folder always excluded");
    Reject(() => (settings with { ExcludedFolders = ["../bad"] }).Validated(), "paths in exclusions rejected");
    store.Save(settings with { UpdateFolderName = "Updates" });
    Check(store.Load().UpdateFolderName == "VNCManagerUpdate" && store.Load().ExcludedFolders.Contains("Updates"), "old update folder setting migrated and excluded");
    Check(File.ReadAllText(store.FilePath).Contains("VNCManagerUpdate"), "migration saved to JSON");
    Reject(() => (settings with { ShortcutsFolder = "relative" }).Validated(), "relative paths rejected");
    Reject(() => (settings with { FileExtensions = ["*.lnk"] }).Validated(), "wildcard extensions rejected");
    Check((settings with { RefreshIntervalSeconds = 0 }).Validated().RefreshIntervalSeconds == 0, "timer can be disabled");
    File.WriteAllText(store.FilePath, "{broken");
    Reject(() => store.Load(), "corrupt JSON reported");
    Check(File.ReadAllText(store.FilePath) == "{broken", "corrupt JSON is not overwritten on read");
    using var cancellation = new CancellationTokenSource();
    cancellation.Cancel();
    try { ShortcutScanner.Scan(settings, cancellation.Token); throw new Exception("Cancellation not observed"); }
    catch (OperationCanceledException) { Check(true, "scan cancellation"); }
    Check(Loc.NormalizeLanguage(null) == Loc.LanguageSystem && Loc.NormalizeLanguage("EN") == Loc.LanguageEnglish &&
        Loc.NormalizeLanguage("ru-RU") == Loc.LanguageRussian, "language values normalized");
    Loc.Apply(Loc.LanguageEnglish);
    Check(Loc.Get("Favorites") == "Favorites", "english embedded resources");
    Loc.Apply(Loc.LanguageRussian);
    Check(Loc.Get("Favorites") == "Избранное", "russian satellite resources");
    Loc.Apply(Loc.LanguageSystem);
    store.Save(settings with { Language = Loc.LanguageEnglish });
    Check(store.Load().Language == Loc.LanguageEnglish, "language persists in settings.json");
    Check(AppVersion.Parse("1.0") == AppVersion.Parse("1.0.0.0"), "version components normalized");
    Check(AppVersion.Parse("1.10") > AppVersion.Parse("1.9"), "versions compared numerically");
    Check(TrayState.IconName(true,true,true) == "tray-error", "critical error takes priority over green update icon");
    Check(TrayState.IconName(false,true,false) == "tray-update", "available update uses green icon");
    Check(TrayState.IconName(false,false,false) == "tray-light", "cleared update returns to normal icon");
    var feedRoot = Path.Combine(root, "feed-tests");
    Directory.CreateDirectory(feedRoot);
    var feedSettings = settings with { ShortcutsFolder = feedRoot };
    Check(Updates.Check(feedSettings, AppVersion.Parse("1.0")) is null && Directory.Exists(Updates.Folder(feedSettings)),
        "missing feed is quiet and Updates directory is created");
    var feed = Updates.Folder(feedSettings);
    Directory.CreateDirectory(Path.Combine(feed,"nested"));
    File.WriteAllText(Path.Combine(feed,"nested","hidden.lnk"),"fixture");
    File.WriteAllText(Path.Combine(feedRoot,"visible.lnk"),"fixture");
    Check(ShortcutScanner.Scan(feedSettings).Count == 1, "entire Updates subtree excluded from connection menu");
    var renamed = feedSettings with { UpdateFolderName = "Releases" };
    Directory.Move(feed,Updates.Folder(renamed));
    Check(ShortcutScanner.Scan(renamed).Count == 1, "custom update folder also excluded");
    feedSettings = renamed; feed = Updates.Folder(renamed);
    var manifestPath = Path.Combine(feed,"version.json");
    File.WriteAllText(Path.Combine(feed,"release.zip"),"fixture");
    var manifest = new UpdateManifest("1.1","release.zip",new string('0',64),"Test release");
    void SaveManifest(UpdateManifest value) => File.WriteAllText(manifestPath,System.Text.Json.JsonSerializer.Serialize(value));
    SaveManifest(manifest);
    Check(Updates.Check(feedSettings,AppVersion.Parse("1.0"))?.DisplayVersion == "1.1", "newer release discovered");
    Check(Updates.Check(feedSettings,AppVersion.Parse("1.1")) is null, "same version not offered");
    Check(Updates.Check(feedSettings,AppVersion.Parse("2.0")) is null, "downgrade not offered");
    var historyPath = Path.Combine(feed,"releases.json");
    var historyEntries = new[] { manifest with { Version = "1.9", Notes = "Older" }, manifest with { Version = "1.10", Notes = "Latest", PublishedAt = DateTimeOffset.UtcNow }, manifest };
    File.WriteAllText(historyPath,System.Text.Json.JsonSerializer.Serialize(historyEntries));
    Check(Updates.History(feedSettings).Select(x => x.Version).SequenceEqual(new[]{"1.10","1.9","1.1"}), "history sorted numerically newest first");
    Check(Updates.Check(feedSettings,AppVersion.Parse("1.0"))?.DisplayVersion == "1.10", "latest history release takes precedence over legacy manifest");
    Check(Updates.History(feedSettings)[0].Notes == "Latest" && Updates.History(feedSettings)[0].PublishedAt is not null, "history preserves descriptions and dates");
    File.WriteAllText(historyPath,System.Text.Json.JsonSerializer.Serialize(new[]{manifest,manifest with { Version="1.1.0.0" }}));
    Reject(() => Updates.History(feedSettings), "equivalent duplicate history versions rejected");
    File.WriteAllText(historyPath,"{invalid");
    Reject(() => Updates.Check(feedSettings,AppVersion.Parse("1.0")), "corrupt history not silently replaced with legacy data");
    File.WriteAllText(historyPath,"[]");
    Check(Updates.Check(feedSettings,AppVersion.Parse("1.0")) is null, "empty history offers no update");
    File.Delete(historyPath);
    Check(Updates.History(feedSettings).Count == 1, "legacy manifest supported as history");
    SaveManifest(manifest with { Package = "../escape.zip" });
    Reject(() => Updates.Check(feedSettings,AppVersion.Parse("1.0")), "manifest cannot reference files outside update folder");
    SaveManifest(manifest with { Sha256 = "invalid" });
    Reject(() => Updates.Check(feedSettings,AppVersion.Parse("1.0")), "invalid checksum rejected");
    File.WriteAllText(manifestPath,"{bad json");
    Reject(() => Updates.Check(feedSettings,AppVersion.Parse("1.0")), "malformed update manifest rejected");
    var install = Path.Combine(root,"installation"); Directory.CreateDirectory(Path.Combine(install,"app"));
    File.WriteAllText(Path.Combine(install,"app","keep.txt"),"current version");
    Reject(() => Updates.PrepareAsync(new(manifest,Path.Combine(feed,"release.zip")),install,default).GetAwaiter().GetResult(),
        "bad package checksum rejected before installation");
    Check(File.ReadAllText(Path.Combine(install,"app","keep.txt")) == "current version" && Directory.GetDirectories(install,".update-*").Length == 0,
        "rejected package preserves current app and cleans staging");
    void WriteZip(string file, string entry, bool symlink = false)
    {
        using var zip = System.IO.Compression.ZipFile.Open(file,System.IO.Compression.ZipArchiveMode.Create);
        var item = zip.CreateEntry(entry);
        if (symlink) item.ExternalAttributes = unchecked((int)0xA1FF0000);
        using var writer = new StreamWriter(item.Open()); writer.Write("fixture");
    }
    foreach(var entry in new[]{"../escape.txt","app/../../escape.txt","app/unsafe:stream","app/../bad.txt","other/file.txt","app/bad./file"})
    {
        var file = Path.Combine(root,Guid.NewGuid()+".zip"); WriteZip(file,entry);
        var stage = Path.Combine(root,Guid.NewGuid().ToString()); Directory.CreateDirectory(stage);
        Reject(() => Updates.ExtractChecked(file,stage), "unsafe ZIP entry rejected: " + entry);
    }
    var linkZip = Path.Combine(root,"link.zip"); WriteZip(linkZip,"app/link",true);
    Reject(() => Updates.ExtractChecked(linkZip,install), "ZIP symlink rejected");
    var validZip = Path.Combine(root,"valid.zip"); WriteZip(validZip,"app/Assets/icon.txt");
    var validStage = Path.Combine(root,"valid-stage"); Directory.CreateDirectory(validStage);
    Updates.ExtractChecked(validZip,validStage);
    Check(File.ReadAllText(Path.Combine(validStage,"app","Assets","icon.txt")) == "fixture", "valid package paths extracted");
    Reject(() => Updates.ValidatePayload(Path.Combine(validStage,"app"),"1.1"), "incomplete application payload rejected");
    Reject(() => (settings with { UpdateFolderName = "../outside" }).Validated(), "update folder path escape rejected");
    Reject(() => (settings with { UpdateCheckIntervalSeconds = 1 }).Validated(), "update check interval validated");
    var feedArgument = Array.IndexOf(args, "--feed");
    if (feedArgument >= 0 && feedArgument + 1 < args.Length)
    {
        var published = Updates.Check(settings with { ShortcutsFolder = Path.GetFullPath(args[feedArgument + 1]) }, AppVersion.Parse("0.0"));
        Check(published is not null, "published release discovered");
        var prepared = Updates.PrepareAsync(published!, install, default).GetAwaiter().GetResult();
        Check(File.Exists(Path.Combine(prepared, "app", "VncTray.exe")), "full published package verified and prepared");
        Check(File.ReadAllText(Path.Combine(install,"app","keep.txt")) == "current version", "preparation preserves installed application");
    }
    Console.WriteLine($"All {passed} checks passed.");
}
finally { Directory.Delete(root, recursive: true); }
