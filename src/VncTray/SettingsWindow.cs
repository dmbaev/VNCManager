using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using VncTray.Core;

namespace VncTray;

internal sealed class SettingsWindow : Window
{
    private readonly string configPath;
    private readonly TextBox folder = new();
    private readonly NumberBox interval = Number();
    private readonly TextBox extensions = new();
    private readonly ToggleSwitch recursive = new();
    private readonly ToggleSwitch startup = new();
    private readonly TextBox excluded = new() { AcceptsReturn = true, Height = 116, TextWrapping = TextWrapping.Wrap };
    private readonly TextBox updateFolder = new();
    private readonly NumberBox updateInterval = Number();
    private readonly ComboBox language = new() { HorizontalAlignment = HorizontalAlignment.Left, MinWidth = 260 };
    private readonly TextBlock updateStatus = Text("");
    private readonly TextBlock status = Text("");
    private readonly TextBlock history = Text("");
    private readonly TextBlock subtitle = new() { Opacity = .7 };
    private readonly TextBlock aboutName = new() { FontSize = 16, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold };
    private readonly TextBlock aboutVersion = Text("");
    private readonly TextBlock languageHint = Text("");
    private readonly TextBlock exclusionsHelp = Text("");
    private readonly TextBlock historyFromFolder = Text("");
    private readonly TextBlock modeLabel = Text("");
    private readonly TextBlock trayHelp = Text("");
    private readonly TextBlock startupCardTitle = new() { FontSize = 18, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold };
    private readonly TextBlock aboutCardTitle = new() { FontSize = 18, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold };
    private readonly TextBlock trayCardTitle = new() { FontSize = 18, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold };
    private readonly TextBlock connectionsCardTitle = new() { FontSize = 18, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold };
    private readonly TextBlock exclusionsCardTitle = new() { FontSize = 18, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold };
    private readonly TextBlock updateSourceCardTitle = new() { FontSize = 18, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold };
    private readonly TextBlock historyCardTitle = new() { FontSize = 18, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold };
    private readonly Button save = new() { HorizontalAlignment = HorizontalAlignment.Right };
    private readonly Button openConfig = new();
    private readonly Button administrator = new();
    private readonly Button historyButton = new() { HorizontalAlignment = HorizontalAlignment.Left };
    private readonly Button openConnections = new() { HorizontalAlignment = HorizontalAlignment.Left };
    private readonly Button checkUpdates = new();
    private readonly Button installUpdate = new();
    private readonly HyperlinkButton githubLink = new() { NavigateUri = new Uri(Loc.RepositoryUrl) };
    private readonly TabViewItem tabConnections = new() { IsClosable = false, IconSource = new SymbolIconSource { Symbol = Symbol.Remote } };
    private readonly TabViewItem tabUpdates = new() { IsClosable = false, IconSource = new SymbolIconSource { Symbol = Symbol.Sync } };
    private readonly TabViewItem tabApplication = new() { IsClosable = false, IconSource = new SymbolIconSource { Symbol = Symbol.Setting } };
    private readonly TabView tabs;
    private bool loadingLanguage;
    private bool historyCustom;

    public Func<Settings, Task>? SaveSettings { get; set; }
    public Func<Task<string>>? ReadHistory { get; set; }
    public Func<Task>? RetryAsAdministrator { get; set; }
    public Func<Task>? CheckForUpdates { get; set; }
    public Func<Task>? InstallUpdate { get; set; }
    public Action? OpenConnectionsFolder { get; set; }
    public Action? LanguageChanged { get; set; }

    private static NumberBox Number() => new() { Minimum = 0, Maximum = 86400, SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Compact };
    private static TextBlock Text(string text) => new() { Text = text, TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true };
    private static Brush ThemeBrush(string key)
    {
        if (Application.Current.Resources.ThemeDictionaries.TryGetValue("Dark", out var darkDict) &&
            darkDict is ResourceDictionary dark &&
            dark.TryGetValue(key, out var darkValue) && darkValue is Brush darkBrush &&
            IsDarkTheme())
            return darkBrush;
        return (Brush)Application.Current.Resources[key];
    }
    private static bool IsDarkTheme()
    {
        try
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("AppsUseLightTheme") is not int value || value == 0;
        }
        catch (System.Security.SecurityException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
    }
    private static Border Card(TextBlock title, params UIElement[] children)
    {
        var body = new StackPanel { Spacing = 14 };
        body.Children.Add(title);
        foreach (var child in children) body.Children.Add(child);
        return new Border
        {
            CornerRadius = new CornerRadius(18),
            Padding = new Thickness(20),
            BorderThickness = new Thickness(1),
            BorderBrush = new SolidColorBrush(Windows.UI.Color.FromArgb(55, 150, 190, 230)),
            Background = ThemeBrush("CardBackgroundFillColorDefaultBrush"),
            Child = body
        };
    }
    private static ScrollViewer Page(params UIElement[] cards)
    {
        var panel = new StackPanel { Spacing = 16, Margin = new Thickness(4, 16, 4, 4) };
        foreach (var card in cards) panel.Children.Add(card);
        return new ScrollViewer { Content = panel, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    }

    public SettingsWindow(string configPath)
    {
        this.configPath = configPath;
        SystemBackdrop = new DesktopAcrylicBackdrop();
        AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "Assets", "app.ico"));
        AppWindow.Resize(new Windows.Graphics.SizeInt32(760, 860));
        var root = new Grid { Padding = new Thickness(24), RowSpacing = 16 };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var heading = new StackPanel { Spacing = 4 };
        heading.Children.Add(new TextBlock { Text = Loc.Get("AppDisplayName"), FontSize = 30, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold });
        heading.Children.Add(subtitle);
        root.Children.Add(heading);

        administrator.Click += async (_, _) => { if (RetryAsAdministrator is not null) await RetryAsAdministrator(); };
        openConfig.Click += (_, _) =>
        {
            try
            {
                var directory = Path.GetDirectoryName(configPath)!;
                Directory.CreateDirectory(directory);
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(directory) { UseShellExecute = true });
            }
            catch (Exception ex) { SetStatus(Loc.Format("OpenFolderFailed", ex.Message)); }
        };
        historyButton.Click += async (_, _) =>
        {
            historyButton.IsEnabled = false;
            history.Text = Loc.Get("LoadingHistory");
            try
            {
                history.Text = ReadHistory is null ? Loc.Get("HistoryUnavailable") : await ReadHistory();
                historyCustom = true;
            }
            catch (Exception ex) { history.Text = Loc.Format("HistoryReadFailed", ex.Message); historyCustom = true; }
            finally { historyButton.IsEnabled = true; }
        };
        var historyScroll = new ScrollViewer
        {
            Content = history,
            Height = 230,
            Padding = new Thickness(12),
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
        };
        openConnections.Click += (_, _) => OpenConnectionsFolder?.Invoke();
        checkUpdates.Click += async (_, _) => { if (CheckForUpdates is not null) await CheckForUpdates(); };
        installUpdate.Click += async (_, _) => { if (InstallUpdate is not null) await InstallUpdate(); };
        var updateActions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
        updateActions.Children.Add(checkUpdates);
        updateActions.Children.Add(installUpdate);
        language.SelectionChanged += (_, _) =>
        {
            if (loadingLanguage || language.SelectedItem is not ComboBoxItem item || item.Tag is not string code) return;
            Loc.Apply(code);
            ApplyLocalization();
            LanguageChanged?.Invoke();
        };

        tabConnections.Content = Page(
            Card(connectionsCardTitle, folder, extensions, interval, recursive, openConnections),
            Card(exclusionsCardTitle, excluded, exclusionsHelp));
        tabUpdates.Content = Page(
            Card(updateSourceCardTitle, updateFolder, updateInterval, updateActions, new ScrollViewer { Content = updateStatus, MaxHeight = 72 }),
            Card(historyCardTitle, historyFromFolder, historyButton, historyScroll));
        tabApplication.Content = Page(
            Card(startupCardTitle, language, languageHint, startup, openConfig, administrator, modeLabel, Text(configPath)),
            Card(aboutCardTitle, aboutName, aboutVersion, githubLink),
            Card(trayCardTitle, trayHelp));
        tabs = new TabView { IsAddTabButtonVisible = false, CanDragTabs = false, CanReorderTabs = false, TabWidthMode = TabViewWidthMode.Equal };
        tabs.TabItems.Add(tabConnections);
        tabs.TabItems.Add(tabUpdates);
        tabs.TabItems.Add(tabApplication);
        Grid.SetRow(tabs, 1);
        root.Children.Add(tabs);
        var footer = new Grid { ColumnSpacing = 16 };
        footer.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        footer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        footer.Children.Add(new ScrollViewer { Content = status, MaxHeight = 64 });
        save.Style = (Style)Application.Current.Resources["AccentButtonStyle"];
        Grid.SetColumn(save, 1);
        footer.Children.Add(save);
        Grid.SetRow(footer, 2);
        root.Children.Add(footer);
        Content = root;
        save.Click += async (_, _) =>
        {
            save.IsEnabled = false;
            try
            {
                if (!double.IsFinite(interval.Value) || interval.Value != Math.Truncate(interval.Value) ||
                    !double.IsFinite(updateInterval.Value) || updateInterval.Value != Math.Truncate(updateInterval.Value))
                    throw new InvalidDataException(Loc.Get("IntervalsMustBeInteger"));
                var next = new Settings
                {
                    ShortcutsFolder = folder.Text,
                    RefreshIntervalSeconds = checked((int)interval.Value),
                    IncludeSubfolders = recursive.IsOn,
                    FileExtensions = extensions.Text.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries),
                    StartWithWindows = startup.IsOn,
                    UpdateFolderName = updateFolder.Text.Trim(),
                    ExcludedFolders = excluded.Text.Split(['\r', '\n'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries),
                    UpdateCheckIntervalSeconds = checked((int)updateInterval.Value),
                    Language = SelectedLanguage()
                }.Validated();
                Loc.Apply(next.Language);
                ApplyLocalization();
                LanguageChanged?.Invoke();
                if (SaveSettings is not null) await SaveSettings(next);
                excluded.Text = string.Join(Environment.NewLine, next.ExcludedFolders);
                history.Text = Loc.Get("HistoryHintAfterSave");
                historyCustom = false;
            }
            catch (Exception ex) { SetStatus(Loc.Format("NotSaved", ex.Message)); }
            finally { save.IsEnabled = true; }
        };
        ApplyLocalization();
        WindowChrome.Apply(this);
    }

    public void ApplyLocalization()
    {
        Title = Loc.Format("SettingsTitle", AppVersion.Display);
        subtitle.Text = Loc.Format("SettingsSubtitle", AppVersion.Display);
        folder.Header = Loc.Get("FolderHeader");
        folder.PlaceholderText = Loc.Get("FolderPlaceholder");
        interval.Header = Loc.Get("RefreshIntervalHeader");
        extensions.Header = Loc.Get("ExtensionsHeader");
        recursive.Header = Loc.Get("IncludeSubfolders");
        startup.Header = Loc.Get("StartWithWindows");
        excluded.Header = Loc.Get("ExcludedFoldersHeader");
        updateFolder.Header = Loc.Get("UpdateFolderHeader");
        updateInterval.Header = Loc.Get("UpdateIntervalHeader");
        language.Header = Loc.Get("LanguageHeader");
        if (!historyCustom) history.Text = Loc.Get("HistoryHint");
        save.Content = Loc.Get("SaveSettings");
        openConfig.Content = Loc.Get("OpenSettingsFolder");
        administrator.Content = Loc.Get("RetryAsAdmin");
        historyButton.Content = Loc.Get("LoadHistory");
        openConnections.Content = Loc.Get("OpenConnectionsFolder");
        checkUpdates.Content = Loc.Get("CheckUpdates");
        installUpdate.Content = Loc.Get("InstallUpdate");
        tabConnections.Header = Loc.Get("TabConnections");
        tabUpdates.Header = Loc.Get("TabUpdates");
        tabApplication.Header = Loc.Get("TabApplication");
        connectionsCardTitle.Text = Loc.Get("CardConnections");
        exclusionsCardTitle.Text = Loc.Get("CardExclusions");
        exclusionsHelp.Text = Loc.Get("ExclusionsHelp");
        updateSourceCardTitle.Text = Loc.Get("CardUpdateSource");
        historyCardTitle.Text = Loc.Get("CardVersionHistory");
        historyFromFolder.Text = Loc.Get("HistoryFromFolder");
        startupCardTitle.Text = Loc.Get("CardStartup");
        aboutCardTitle.Text = Loc.Get("CardAbout");
        trayCardTitle.Text = Loc.Get("CardTray");
        languageHint.Text = Loc.Get("LanguageRestartHint");
        aboutName.Text = Loc.Get("AppDisplayName");
        aboutVersion.Text = Loc.Format("AboutVersion", AppVersion.Display);
        githubLink.Content = Loc.Get("AboutGitHub");
        githubLink.NavigateUri = new Uri(Loc.RepositoryUrl);
        modeLabel.Text = Elevation.IsAdministrator ? Loc.Get("ModeAdmin") : Loc.Get("ModeUser");
        trayHelp.Text = Loc.Get("TrayHelp");
        FillLanguageOptions(SelectedLanguage());
    }

    private void FillLanguageOptions(string selected)
    {
        loadingLanguage = true;
        try
        {
            // Keep existing ComboBoxItems. Clearing a live selection throws COMException 0x80070490.
            if (language.Items.Count == 0)
            {
                language.Items.Add(new ComboBoxItem { Tag = Loc.LanguageSystem });
                language.Items.Add(new ComboBoxItem { Tag = Loc.LanguageEnglish });
                language.Items.Add(new ComboBoxItem { Tag = Loc.LanguageRussian });
            }
            foreach (var entry in language.Items)
            {
                if (entry is ComboBoxItem item && item.Tag is string code)
                    item.Content = Loc.Get(LanguageOptionLabel(code));
            }
            var index = Loc.NormalizeLanguage(selected) switch
            {
                Loc.LanguageEnglish => 1,
                Loc.LanguageRussian => 2,
                _ => 0
            };
            if (language.SelectedIndex != index) language.SelectedIndex = index;
        }
        finally { loadingLanguage = false; }
    }

    private static string LanguageOptionLabel(string code) => Loc.NormalizeLanguage(code) switch
    {
        Loc.LanguageEnglish => "LanguageEnglish",
        Loc.LanguageRussian => "LanguageRussian",
        _ => "LanguageSystem"
    };

    private string SelectedLanguage() =>
        language.SelectedItem is ComboBoxItem { Tag: string code } ? Loc.NormalizeLanguage(code) : Loc.LanguageSystem;

    public void Load(Settings settings)
    {
        folder.Text = settings.ShortcutsFolder;
        interval.Value = settings.RefreshIntervalSeconds;
        extensions.Text = string.Join(", ", settings.FileExtensions);
        recursive.IsOn = settings.IncludeSubfolders;
        startup.IsOn = settings.StartWithWindows;
        updateFolder.Text = settings.UpdateFolderName;
        updateInterval.Value = settings.UpdateCheckIntervalSeconds;
        excluded.Text = string.Join(Environment.NewLine, settings.Validated().ExcludedFolders);
        FillLanguageOptions(Loc.NormalizeLanguage(settings.Language));
    }

    public void SetStatus(string message) => status.Text = message;
    public void ShowHistory(string message) { history.Text = message; historyCustom = true; tabs.SelectedIndex = 1; Activate(); }
    public void SetUpdateStatus(string message) => updateStatus.Text = message;
}
