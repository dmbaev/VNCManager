using System.Diagnostics;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using VncTray.Core;

namespace VncTray;

public partial class App : Application
{
    private readonly string dataFolder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "VncTray");
    private readonly CancellationTokenSource shutdown = new();
    private readonly SemaphoreSlim refreshLock = new(1);
    private Mutex? instance;
    private SettingsStore store = null!;
    private PathListStore favorites = null!;
    private PathListStore history = null!;
    private Settings settings = new();
    private SettingsWindow window = null!;
    private TrayIcon tray = null!;
    private DispatcherQueueTimer timer = null!;
    private DispatcherQueueTimer updateTimer = null!;
    private AvailableUpdate? availableUpdate;
    private readonly HashSet<string> notifiedVersions = [];
    private bool checkingUpdates;
    private bool installingUpdate;
    private bool exiting;
    private Window? previewWindow;
    private bool elevationAttempted;
    private bool changingPrivileges;
    private ElevatedRetry lastRetry = new("refresh");
    private const string ReturnAfterUpdate = "VNC_MANAGER_RETURN_TO_NORMAL";

    public App()
    {
        UnhandledException += (_, e) => Log(e.Exception);
        InitializeComponent();
    }

    protected override async void OnLaunched(LaunchActivatedEventArgs args)
    {
        if (Environment.GetCommandLineArgs().Contains("--preview-tray-menu"))
        {
            var queue = DispatcherQueue.GetForCurrentThread();
            tray = new TrayIcon(action => queue.TryEnqueue(() => action()));
            tray.Result = new([
                new("Серверы", "", [new("Сервер приложений", @"C:\Demo\Сервер приложений.vnc"),
                    new("Филиал", "", [new("Рабочая станция", @"C:\Demo\Филиал\Рабочая станция.lnk")])]),
                new("Офис — удалённый компьютер", @"C:\Demo\Офис — удалённый компьютер.lnk")], [], 3);
            tray.FavoritePaths = () => [@"C:\Demo\Сервер приложений.vnc"];
            tray.RecentPaths = () => [@"C:\Demo\Офис — удалённый компьютер.lnk"];
            tray.AddFavorite = _ => { };
            tray.RemoveFavorite = _ => { };
            tray.Status = Loc.Get("PreviewStatus");
            void PreviewAction() { tray.Status = Loc.Get("PreviewActionDone"); tray.ShowMenu(); }
            tray.OpenFile = _ => PreviewAction();
            tray.Refresh = PreviewAction; tray.Settings = PreviewAction;
            var previewButton = new Microsoft.UI.Xaml.Controls.Button { Content = Loc.Get("PreviewOpenMenu"),
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            previewButton.Click += (_, _) => tray.ShowMenu();
            var previewRoot = new Microsoft.UI.Xaml.Controls.Grid();
            previewRoot.Children.Add(previewButton);
            previewWindow = new Window { Title = Loc.Get("PreviewTitle"), Content = previewRoot };
            previewWindow.AppWindow.Resize(new Windows.Graphics.SizeInt32(420, 200));
            WindowChrome.Apply(previewWindow);
            previewWindow.Closed += (_, _) => Quit();
            previewWindow.Activate();
            return;
        }
        ElevatedRetry? retry;
        try { retry = Elevation.ReceiveRetry(); }
        catch (Exception ex) { NativeError(ex.Message); Exit(); return; }
        elevationAttempted = retry is not null;
        if (retry?.Operation == "update") Environment.SetEnvironmentVariable(ReturnAfterUpdate, "1");
        instance = new Mutex(true, @"Local\VncTray.Manager", out var first);
        if (!first) { instance.Dispose(); Exit(); return; }
        try
        {
            store = new SettingsStore(Path.Combine(dataFolder, "settings.json"));
            favorites = new PathListStore(Path.Combine(dataFolder, "favorites.json"));
            history = new PathListStore(Path.Combine(dataFolder, "history.json"), maxCount: 12);
            var initial = !File.Exists(store.FilePath);
            string? error = null;
            Exception? settingsError = null;
            try
            {
                if (initial) store.Save(settings);
                else settings = store.Load();
                StartupService.Apply(settings.StartWithWindows);
            }
            catch (Exception ex) { settingsError = ex; error = Loc.Format("SettingsError", ex.Message); Log(ex); }
            Loc.Apply(settings.Language);
            window = new SettingsWindow(store.FilePath);
            window.Load(settings);
            window.SaveSettings = SaveSettings;
            window.RetryAsAdministrator = async () => await RetryWithAdministrator(lastRetry, manual: true);
            window.ReadHistory = async () =>
            {
                var snapshot = settings;
                IReadOnlyList<UpdateManifest> releases;
                try { releases = await Task.Run(() => Updates.History(snapshot)); }
                catch (Exception ex) when (AccessErrors.IsPermissionDenied(ex))
                {
                    await RetryWithAdministrator(new("history"));
                    throw;
                }
                return releases.Count == 0 ? Loc.Get("HistoryEmpty") : string.Join("\n\n", releases.Select(release =>
                    Loc.Format("HistoryVersion", AppVersion.Format(AppVersion.Parse(release.Version))) +
                    (AppVersion.Parse(release.Version) == AppVersion.Current ? Loc.Get("HistoryInstalled") : "") +
                    (release.PublishedAt is { } date ? " • " + date.ToLocalTime().ToString("dd.MM.yyyy HH:mm") : "") +
                    "\n" + (string.IsNullOrWhiteSpace(release.Notes) ? Loc.Get("HistoryNoNotes") : release.Notes)));
            };
            window.AppWindow.Closing += (_, e) =>
            {
                if (!exiting) { e.Cancel = true; window.AppWindow.Hide(); }
            };
            tray = new TrayIcon(action =>
                window.DispatcherQueue.TryEnqueue(() =>
                {
                    try { action(); }
                    catch (Exception ex) { Report(ex); }
                }));
            tray.OpenFile = path => Launch(path);
            tray.Settings = () => { window.Load(settings); window.Activate(); };
            tray.Refresh = async () => { await RefreshAsync(reload: true); await CheckUpdatesAsync(); };
            tray.Exit = Quit;
            tray.FavoritePaths = () => SafeLoadPaths(favorites);
            tray.RecentPaths = () => SafeLoadPaths(history);
            tray.AddFavorite = path => SafeMutatePaths(favorites, store => store.Add(path));
            tray.RemoveFavorite = path => SafeMutatePaths(favorites, store => store.Remove(path));
            tray.RemoveRecent = path => SafeMutatePaths(history, store => store.Remove(path));
            window.OpenConnectionsFolder = () => Launch(settings.ShortcutsFolder, recordHistory: false);
            window.CheckForUpdates = CheckUpdatesAsync;
            window.InstallUpdate = InstallUpdateAsync;
            timer = window.DispatcherQueue.CreateTimer();
            timer.Tick += async (_, _) => await RefreshAsync(reload: true);
            updateTimer = window.DispatcherQueue.CreateTimer();
            updateTimer.Tick += async (_, _) => await CheckUpdatesAsync();
            ConfigureTimer();
            window.LanguageChanged = () => tray.RefreshAppearance();
            window.Activate();
            if (!initial && error is null) window.AppWindow.Hide();
            window.DispatcherQueue.TryEnqueue(() =>
            {
                try { Installation.ReportReady(); }
                catch (Exception ex) { Log(ex); }
            });
            if (retry is null && Elevation.IsAdministrator && (Environment.GetEnvironmentVariable(ReturnAfterUpdate) == "1" ||
                Environment.GetCommandLineArgs().Contains("--update-ready")))
                _ = ReturnToNormalAsync();
            await CheckUpdatesAsync();
            await RefreshAsync(reload: false);
            if (error is not null)
            {
                tray.SetCriticalError(error);
                tray.Status = Loc.Get("CriticalSettingsError");
                window.SetStatus(error + "\n" + Loc.Get("SettingsJsonPreserved"));
            }
            if (initial || error is not null) window.Activate();
            var updateErrorPath = Path.Combine(Installation.Root, ".last-update-error.txt");
            if (Installation.CanUpdate && File.Exists(updateErrorPath))
            {
                window.SetUpdateStatus(Loc.Format("PreviousUpdateFailed", File.ReadAllText(updateErrorPath)));
                window.Activate();
            }
            if (settingsError is not null && AccessErrors.IsPermissionDenied(settingsError))
                await RetryWithAdministrator(new("refresh"));
            if (retry?.Operation == "save" && retry.Settings is not null) await SaveSettings(retry.Settings);
            if (retry?.Operation == "launch" && retry.Path is not null) Launch(retry.Path);
            if (retry?.Operation == "history") window.ShowHistory(await window.ReadHistory!());
            if (retry?.Operation == "update")
            {
                await CheckUpdatesAsync();
                await InstallUpdateAsync();
                if (!exiting) await ReturnToNormalAsync();
            }
        }
        catch (Exception ex)
        {
            Log(ex);
            NativeError(ex.Message);
            Quit();
        }
    }

    private void ConfigureTimer()
    {
        SetInterval(timer, settings.RefreshIntervalSeconds);
        SetInterval(updateTimer, settings.UpdateCheckIntervalSeconds);
    }

    private static void SetInterval(DispatcherQueueTimer target, int seconds)
    {
        if (seconds == 0) { target.Stop(); return; }
        var interval = TimeSpan.FromSeconds(seconds);
        if (target.Interval != interval) target.Interval = interval;
        if (!target.IsRunning) target.Start();
    }

    private void SetSettings(Settings next)
    {
        if (settings.ShortcutsFolder != next.ShortcutsFolder || settings.UpdateFolderName != next.UpdateFolderName)
        {
            availableUpdate = null;
            tray.SetUpdateAvailable(null);
            window.SetUpdateStatus(Loc.Get("UpdateSourceChanged"));
        }
        settings = next;
        Loc.Apply(next.Language);
        window.ApplyLocalization();
        tray.RefreshAppearance();
        ConfigureTimer();
    }

    private async Task SaveSettings(Settings next)
    {
        if (installingUpdate) throw new InvalidOperationException(Loc.Get("WaitForUpdate"));
        await refreshLock.WaitAsync();
        try
        {
            next = next.Validated();
            StartupService.Apply(next.StartWithWindows);
            try { store.Save(next); }
            catch { StartupService.Apply(settings.StartWithWindows); throw; }
            SetSettings(next);
        }
        catch (Exception ex) when (AccessErrors.IsPermissionDenied(ex))
        {
            await RetryWithAdministrator(new("save", next));
            throw;
        }
        finally { refreshLock.Release(); }
        await RefreshAsync(reload: false);
        await CheckUpdatesAsync();
    }

    private async Task RefreshAsync(bool reload)
    {
        if (exiting || installingUpdate || changingPrivileges || !await refreshLock.WaitAsync(0)) return;
        try
        {
            if (reload)
            {
                var next = store.Load();
                StartupService.Apply(next.StartWithWindows);
                SetSettings(next);
            }
            var snapshot = settings;
            var result = await Task.Run(() => ShortcutScanner.Scan(snapshot, shutdown.Token), shutdown.Token);
            if (exiting) return;
            tray.Result = result;
            tray.SetCriticalError(result.CriticalError);
            tray.Status = result.CriticalError is not null ? Loc.Get("CriticalFolderUnavailable") :
                Loc.Format("ConnectionsCount", result.Count) + (result.Warnings.Count > 0 ? Loc.Get("HasWarnings") : "");
            window.SetStatus(Loc.Format("RefreshedStatus", DateTime.Now.ToString("T"), result.Count) +
                (result.Warnings.Count == 0 ? "" : "\n" + string.Join("\n", result.Warnings.Take(5))));
            if (result.AccessDenied) await RetryWithAdministrator(new("refresh"));
        }
        catch (OperationCanceledException) when (exiting) { }
        catch (Exception ex)
        {
            Log(ex);
            if (!exiting)
            {
                tray.SetCriticalError(ex.Message);
                tray.Status = Loc.Get("CriticalOpenSettings");
                window.SetStatus(ex.Message);
                if (AccessErrors.IsPermissionDenied(ex)) await RetryWithAdministrator(new("refresh"));
            }
        }
        finally { refreshLock.Release(); }
    }

    private async void Launch(string path, bool recordHistory = true)
    {
        try
        {
            // Keep viewers/shell apps out of app\ as their working directory — that locks folder renames during updates.
            var start = new ProcessStartInfo(path) { UseShellExecute = true };
            var directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrWhiteSpace(directory)) start.WorkingDirectory = directory;
            Process.Start(start);
            if (recordHistory && File.Exists(path))
                SafeMutatePaths(history, store => store.Record(path));
        }
        catch (Exception ex)
        {
            Report(ex);
            if (AccessErrors.IsPermissionDenied(ex)) await RetryWithAdministrator(new("launch", Path: path));
        }
    }

    private IReadOnlyList<string> SafeLoadPaths(PathListStore list)
    {
        try { return list.Load(); }
        catch (Exception ex)
        {
            Log(ex);
            return [];
        }
    }

    private void SafeMutatePaths(PathListStore list, Func<PathListStore, IReadOnlyList<string>> mutate)
    {
        try { mutate(list); }
        catch (Exception ex)
        {
            Log(ex);
            window.SetStatus(Loc.Format("ListUpdateFailed", ex.Message));
        }
    }

    private async Task CheckUpdatesAsync()
    {
        if (exiting || checkingUpdates || installingUpdate || changingPrivileges) return;
        checkingUpdates = true;
        var snapshot = settings;
        try
        {
            var result = await Task.Run(() => Updates.Check(snapshot, AppVersion.Current), shutdown.Token);
            if (exiting || installingUpdate || snapshot.ShortcutsFolder != settings.ShortcutsFolder || snapshot.UpdateFolderName != settings.UpdateFolderName) return;
            availableUpdate = result;
            tray.SetUpdateAvailable(result?.DisplayVersion);
            window.SetUpdateStatus(result is null ? Loc.Format("NoNewUpdates", Updates.Folder(snapshot)) :
                Loc.Format("UpdateReady", result.DisplayVersion) +
                (string.IsNullOrWhiteSpace(result.Manifest.Notes) ? "" : "\n" + result.Manifest.Notes));
            if (result is not null && notifiedVersions.Add(result.DisplayVersion)) tray.NotifyUpdate(result.DisplayVersion);
        }
        catch (OperationCanceledException) when (exiting) { }
        catch (Exception ex)
        {
            Log(ex);
            if (!exiting && !installingUpdate && snapshot.ShortcutsFolder == settings.ShortcutsFolder && snapshot.UpdateFolderName == settings.UpdateFolderName)
            {
                availableUpdate = null;
                tray.SetUpdateAvailable(null);
                window.SetUpdateStatus(Loc.Format("UpdateCheckFailed", ex.Message));
                if (AccessErrors.IsPermissionDenied(ex)) await RetryWithAdministrator(new("check"));
            }
        }
        finally { checkingUpdates = false; }
    }

    private async Task InstallUpdateAsync()
    {
        if (exiting || installingUpdate) return;
        if (availableUpdate is null)
        {
            window.SetUpdateStatus(Loc.Get("NoPreparedUpdate"));
            return;
        }
        string? stage = null;
        bool handedOff = false;
        installingUpdate = true;
        tray.Installing = true;
        try
        {
            if (!Installation.CanUpdate) throw new InvalidOperationException(Loc.Get("UpdateNeedsPackage"));
            NormalUserProcess.CheckUpdateAccess();
            var snapshot = settings;
            var update = await Task.Run(() => Updates.Check(snapshot, AppVersion.Current), shutdown.Token)
                ?? throw new InvalidOperationException(Loc.Get("UpdateGone"));
            window.SetUpdateStatus(Loc.Format("PreparingUpdate", update.DisplayVersion));
            using (new FileStream(Path.Combine(Installation.Root, ".update.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None)) { }
            stage = await Task.Run(() => Updates.PrepareAsync(update, Installation.Root, shutdown.Token), shutdown.Token);
            var token = Guid.NewGuid().ToString("N");
            if (Elevation.IsAdministrator) Environment.SetEnvironmentVariable(ReturnAfterUpdate, "1");
            var start = new ProcessStartInfo(Installation.Launcher)
            {
                UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Installation.Root
            };
            start.ArgumentList.Add("--apply-update");
            start.ArgumentList.Add(Path.GetFileName(stage));
            start.ArgumentList.Add(Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture));
            start.ArgumentList.Add(token);
            using var helper = Process.Start(start) ?? throw new IOException(Loc.Get("UpdateHelperStartFailed"));
            var watch = Stopwatch.StartNew();
            while (!File.Exists(Path.Combine(stage, "helper.ready")))
            {
                if (helper.HasExited) throw new IOException(Loc.Get("UpdateHelperFailed"));
                if (watch.Elapsed > TimeSpan.FromSeconds(10))
                {
                    helper.Kill();
                    await helper.WaitForExitAsync();
                    throw new IOException(Loc.Get("UpdateHelperTimeout"));
                }
                await Task.Delay(100);
            }
            handedOff = true;
            Quit();
        }
        catch (Exception ex)
        {
            Log(ex);
            window.SetUpdateStatus(Loc.Format("UpdateNotInstalled", ex.Message));
            window.Activate();
            if (AccessErrors.IsPermissionDenied(ex)) await RetryWithAdministrator(new("update"));
        }
        finally
        {
            installingUpdate = false;
            tray.Installing = false;
            if (!handedOff && stage is not null)
            {
                try { Directory.Delete(stage, recursive: true); }
                catch (Exception ex) { Log(ex); }
            }
        }
    }

    private async Task RetryWithAdministrator(ElevatedRetry retry, bool manual = false)
    {
        if (changingPrivileges || exiting) return;
        lastRetry = retry;
        if (Elevation.IsAdministrator)
        {
            window.SetStatus(Loc.Get("AccessDeniedEvenAdmin"));
            return;
        }
        if (elevationAttempted && !manual) return;
        elevationAttempted = true;
        changingPrivileges = true;
        try
        {
            window.SetStatus(Loc.Get("NeedElevation"));
            await Elevation.RequestAsync(retry);
            Quit();
        }
        catch (System.ComponentModel.Win32Exception ex) when (ex.NativeErrorCode == 1223)
        { window.SetStatus(Loc.Get("ElevationCancelled")); }
        catch (Exception ex)
        {
            Log(ex);
            window.SetStatus(Loc.Format("ElevationFailed", ex.Message));
            window.Activate();
        }
        finally { changingPrivileges = false; }
    }

    private async Task ReturnToNormalAsync()
    {
        if (changingPrivileges || exiting || !Elevation.IsAdministrator) return;
        changingPrivileges = true;
        try
        {
            var watch = Stopwatch.StartNew();
            while (Installation.CanUpdate && File.Exists(Path.Combine(Installation.Root, ".update-pending")))
            {
                if (watch.Elapsed > TimeSpan.FromSeconds(90)) throw new IOException(Loc.Get("UpdateStillPending"));
                await Task.Delay(200);
            }
            await Elevation.RequestAsync(new("refresh"), normalUser: true);
            Quit();
        }
        catch (Exception ex)
        {
            Log(ex);
            window.SetStatus(Loc.Format("ReturnToNormalFailed", ex.Message));
            window.Activate();
        }
        finally { changingPrivileges = false; }
    }

    private void Report(Exception ex)
    {
        Log(ex);
        window.SetStatus(Loc.Format("ErrorPrefix", ex.Message));
        window.Activate();
    }

    private void Log(Exception ex)
    {
        try
        {
            Directory.CreateDirectory(dataFolder);
            var file = Path.Combine(dataFolder, "errors.log");
            if (File.Exists(file) && new FileInfo(file).Length > 1_000_000) File.Move(file, file + ".old", true);
            File.AppendAllText(file, $"{DateTimeOffset.Now:O} {ex}\n");
        }
        catch { }
    }

    private void Quit()
    {
        if (exiting) return;
        exiting = true;
        shutdown.Cancel();
        timer?.Stop();
        updateTimer?.Stop();
        tray?.Dispose();
        instance?.Dispose();
        window?.Close();
        previewWindow?.Close();
        Exit();
        Environment.Exit(0);
    }

    private static void NativeError(string message) => MessageBox(0, message, "VNC Manager", 0x10);
    [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern int MessageBox(nint hwnd, string message, string caption, uint type);
}
