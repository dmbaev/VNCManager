using System.Runtime.InteropServices;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using VncTray.Core;
using Windows.Graphics;
using Windows.System;

namespace VncTray;

internal sealed class TrayMenuWindow : Window, IDisposable
{
    private readonly StackPanel root = new() { Spacing = 0 };
    private readonly StackPanel items = new() { Spacing = 0, Padding = new Thickness(2) };
    private readonly TextBox search = new()
    {
        FontSize = 12,
        MinHeight = 28,
        Margin = new Thickness(6, 6, 6, 4),
        HorizontalAlignment = HorizontalAlignment.Stretch
    };
    private readonly ScrollViewer scroll;
    private readonly nint hwnd;
    private readonly OverlappedPresenter presenter;
    private readonly SubclassProc subclassProc;
    private readonly Action<Action> run;
    private readonly Func<bool> isTrayRightClick;
    private readonly List<Button> buttons = [];
    private MenuFlyout? activeFlyout;
    private Button? activeFlyoutAnchor;
    private TrayIcon? currentTray;
    private int anchorX;
    private int anchorY;
    private bool visible;
    private bool disposed;
    private bool rebuildQueued;

    public TrayMenuWindow(Action<Action> run, Func<bool> isTrayRightClick)
    {
        this.run = run;
        this.isTrayRightClick = isTrayRightClick;
        Title = Loc.Get("MenuTitle");
        search.PlaceholderText = Loc.Get("SearchPlaceholder");
        hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
        subclassProc = WindowSubclass;
        SetWindowSubclass(hwnd, subclassProc, 1, 0);
        AppWindow.IsShownInSwitchers = Environment.GetCommandLineArgs().Contains("--preview-tray-menu");
        presenter = OverlappedPresenter.Create();
        // Window chrome draws a light frame around the root menu; flyouts have none.
        presenter.SetBorderAndTitleBar(false, false);
        presenter.IsResizable = false;
        presenter.IsMaximizable = false;
        presenter.IsMinimizable = false;
        presenter.IsAlwaysOnTop = true;
        AppWindow.SetPresenter(presenter);
        HideWindowFrame();
        var corner = 2;
        DwmSetWindowAttribute(hwnd, 33, ref corner, sizeof(int));
        var borderNone = unchecked((int)0xFFFFFFFE); // DWMWA_COLOR_NONE
        DwmSetWindowAttribute(hwnd, 34, ref borderNone, sizeof(int));
        scroll = new ScrollViewer
        {
            Content = items,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
        };
        root.Children.Add(search);
        root.Children.Add(scroll);
        var surface = new Border
        {
            Child = root,
            CornerRadius = new CornerRadius(12),
            Background = WindowChrome.TrayMenuSurface()
        };
        Content = surface;
        WindowChrome.Apply(this);
        search.TextChanged += (_, _) => QueueRebuild();
        search.KeyDown += OnSearchKeyDown;
        surface.AddHandler(UIElement.KeyDownEvent, new KeyEventHandler(OnKeyDown), true);
        Activated += (_, e) =>
        {
            if (visible && e.WindowActivationState == WindowActivationState.Deactivated && activeFlyout is null)
                HideOnDeactivation();
        };
        AppWindow.Closing += (_, e) => { if (!disposed) { e.Cancel = true; Hide(); } };
    }

    public void Show(TrayIcon tray, int x, int y)
    {
        currentTray = tray;
        anchorX = x;
        anchorY = y;
        activeFlyout?.Hide();
        activeFlyout = null;
        activeFlyoutAnchor = null;
        search.Text = "";
        RebuildItems();
        PositionAndActivate();
        search.Focus(FocusState.Programmatic);
    }

    internal bool IsVisible => visible;

    private void QueueRebuild()
    {
        if (!visible || rebuildQueued) return;
        rebuildQueued = true;
        DispatcherQueue.TryEnqueue(() =>
        {
            rebuildQueued = false;
            if (!visible) return;
            RebuildItems();
            PositionAndActivate(keepFocusOnSearch: true);
        });
    }

    private void RebuildItems()
    {
        var tray = currentTray ?? throw new InvalidOperationException(Loc.Get("MenuNotBound"));
        Title = Loc.Get("MenuTitle");
        search.PlaceholderText = Loc.Get("SearchPlaceholder");
        items.Children.Clear();
        buttons.Clear();
        var query = search.Text;
        var favorites = FilterPaths(tray.FavoritePaths(), query);
        var recent = FilterPaths(tray.RecentPaths(), query);
        var tree = MenuTree.Filter(tray.Result.Entries, query);
        var favoriteSet = new HashSet<string>(tray.FavoritePaths(), StringComparer.OrdinalIgnoreCase);

        var recentSet = new HashSet<string>(tray.RecentPaths(), StringComparer.OrdinalIgnoreCase);
        if (favorites.Count > 0)
        {
            Header(Loc.Get("Favorites"));
            foreach (var path in favorites)
                AddConnection(path, tray, favoriteSet.Contains(path), inRecent: recentSet.Contains(path));
            Separator();
        }
        if (recent.Count > 0)
        {
            var recentEntries = recent
                .Select(path => new ShortcutEntry(ConnectionNames.DisplayName(path), path))
                .ToArray();
            var recentButton = Add(Loc.Get("Recent"), null, folder: true, tooltip: Loc.Get("RecentTooltip"), italic: true);
            recentButton.IsEnabled = true;
            recentButton.Click += (_, _) => OpenFolderMenu(recentButton, recentEntries, tray, favoriteSet);
            recentButton.PointerEntered += (_, _) =>
            {
                if (visible) OpenFolderMenu(recentButton, recentEntries, tray, favoriteSet);
            };
            recentButton.PointerMoved += (_, _) =>
            {
                if (visible) OpenFolderMenu(recentButton, recentEntries, tray, favoriteSet);
            };
            Separator();
        }

        foreach (var entry in tree)
        {
            if (entry.Children is { } children)
            {
                var button = Add(entry.Name, null, folder: true, tooltip: entry.Path);
                button.IsEnabled = true;
                button.Click += (_, _) => OpenFolderMenu(button, children, tray, favoriteSet);
                button.PointerEntered += (_, _) => { if (visible) OpenFolderMenu(button, children, tray, favoriteSet); };
                button.PointerMoved += (_, _) => { if (visible) OpenFolderMenu(button, children, tray, favoriteSet); };
            }
            else AddConnection(entry.Path, tray, favoriteSet.Contains(entry.Path), entry.Name,
                inRecent: recentSet.Contains(entry.Path));
        }

        if (favorites.Count == 0 && recent.Count == 0 && tree.Count == 0)
            Add(string.IsNullOrWhiteSpace(query) ? Loc.Get("NoConnections") : Loc.Get("NothingFound"), null);
        Separator();
        Add(Loc.Get("RefreshShortcuts"), () => tray.Refresh?.Invoke());
        Add(Loc.Get("Exit"), () => tray.Exit?.Invoke());
    }

    private static IReadOnlyList<string> FilterPaths(IReadOnlyList<string> paths, string? query)
    {
        if (string.IsNullOrWhiteSpace(query)) return paths;
        var needle = query.Trim();
        return paths.Where(path => ConnectionNames.DisplayName(path)
            .Contains(needle, StringComparison.OrdinalIgnoreCase)).ToArray();
    }

    private void AddConnection(string path, TrayIcon tray, bool isFavorite, string? label = null, bool inRecent = false)
    {
        label ??= ConnectionNames.DisplayName(path);
        var button = Add(label, () => tray.OpenFile?.Invoke(path), tooltip: ConnectionNames.Tooltip(path));
        AttachItemContext(button, path, tray, isFavorite, inRecent);
    }

    private void AttachItemContext(FrameworkElement target, string path, TrayIcon tray, bool isFavorite, bool inRecent)
    {
        var flyout = new MenuFlyout
        {
            MenuFlyoutPresenterStyle = MenuSurfaceStyle(target),
            SystemBackdrop = null
        };
        var favorite = new MenuFlyoutItem
        {
            Text = isFavorite ? Loc.Get("RemoveFavorite") : Loc.Get("AddFavorite"),
            FontSize = 12
        };
        favorite.Click += (_, _) =>
        {
            if (isFavorite) tray.RemoveFavorite?.Invoke(path);
            else tray.AddFavorite?.Invoke(path);
            QueueRebuild();
        };
        flyout.Items.Add(favorite);
        if (inRecent)
        {
            var forget = new MenuFlyoutItem { Text = Loc.Get("RemoveRecent"), FontSize = 12 };
            forget.Click += (_, _) =>
            {
                tray.RemoveRecent?.Invoke(path);
                QueueRebuild();
            };
            flyout.Items.Add(forget);
        }
        target.ContextFlyout = flyout;
    }

    private void Header(string text) => items.Children.Add(new TextBlock
    {
        Text = text,
        FontSize = 11,
        Opacity = 0.7,
        Margin = new Thickness(8, 4, 8, 2),
        IsHitTestVisible = false
    });

    private Button Add(string label, Action? action, bool folder = false, string? tooltip = null, bool italic = false)
    {
        var row = new Grid { ColumnSpacing = 4 };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.Children.Add(new TextBlock
        {
            Text = label,
            FontSize = 12,
            FontStyle = italic ? Windows.UI.Text.FontStyle.Italic : Windows.UI.Text.FontStyle.Normal,
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center
        });
        if (folder)
        {
            var chevron = new FontIcon { Glyph = "\uE76C", FontSize = 9, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(chevron, 1);
            row.Children.Add(chevron);
        }
        var button = new Button
        {
            Content = row,
            IsEnabled = action is not null || folder,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            MinHeight = 26,
            Padding = new Thickness(6, 3, 6, 3),
            CornerRadius = new CornerRadius(5),
            Style = (Style)Application.Current.Resources["SubtleButtonStyle"]
        };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(button, label);
        ToolTipService.SetToolTip(button, tooltip ?? label);
        if (action is not null) button.Click += (_, _) => { Hide(); run(action); };
        if (!folder) button.PointerEntered += (_, _) => activeFlyout?.Hide();
        buttons.Add(button);
        items.Children.Add(button);
        return button;
    }

    private void Separator() => items.Children.Add(new Border
    {
        Height = 1,
        Margin = new Thickness(4, 2, 4, 2),
        Background = (Brush)Application.Current.Resources["DividerStrokeColorDefaultBrush"]
    });

    private void OpenFolderMenu(Button anchor, IReadOnlyList<ShortcutEntry> entries, TrayIcon tray,
        HashSet<string> favoriteSet)
    {
        if (activeFlyout is not null && activeFlyoutAnchor == anchor) return;
        activeFlyout?.Hide();
        var flyout = new MenuFlyout
        {
            OverlayInputPassThroughElement = scroll,
            ShowMode = Microsoft.UI.Xaml.Controls.Primitives.FlyoutShowMode.Transient,
            SystemBackdrop = null
        };
        flyout.MenuFlyoutPresenterStyle = MenuSurfaceStyle(anchor, maxWidth: 440);
        void Populate(IList<MenuFlyoutItemBase> target, IReadOnlyList<ShortcutEntry> source)
        {
            foreach (var entry in source)
            {
                if (entry.Children is { } children)
                {
                    var sub = CompactSubItem(entry.Name);
                    Populate(sub.Items, children);
                    target.Add(sub);
                }
                else
                {
                    var item = CompactItem(entry.Name);
                    item.Click += (_, _) => { Hide(); run(() => tray.OpenFile?.Invoke(entry.Path)); };
                    AttachItemContext(item, entry.Path, tray, favoriteSet.Contains(entry.Path),
                        tray.RecentPaths().Any(x => string.Equals(x, entry.Path, StringComparison.OrdinalIgnoreCase)));
                    target.Add(item);
                }
            }
        }
        Populate(flyout.Items, entries);
        activeFlyout = flyout;
        activeFlyoutAnchor = anchor;
        flyout.Closed += (_, _) =>
        {
            if (activeFlyout == flyout)
            {
                activeFlyout = null;
                activeFlyoutAnchor = null;
            }
            DispatcherQueue.TryEnqueue(() =>
            {
                var foreground = GetForegroundWindow();
                GetWindowThreadProcessId(foreground, out var pid);
                if (visible && activeFlyout is null && pid != Environment.ProcessId) HideOnDeactivation();
            });
        };
        flyout.ShowAt(anchor, new Microsoft.UI.Xaml.Controls.Primitives.FlyoutShowOptions
        { Placement = Microsoft.UI.Xaml.Controls.Primitives.FlyoutPlacementMode.RightEdgeAlignedTop });
    }

    private static Style MenuSurfaceStyle(FrameworkElement themeSource, double? maxWidth = null)
    {
        var style = new Style(typeof(MenuFlyoutPresenter));
        if (Application.Current.Resources.TryGetValue("DefaultMenuFlyoutPresenterStyle", out var basedOn) && basedOn is Style based)
            style.BasedOn = based;
        style.Setters.Add(new Setter(Control.CornerRadiusProperty, new CornerRadius(12)));
        style.Setters.Add(new Setter(Control.BackgroundProperty, WindowChrome.TrayMenuSurface(themeSource)));
        style.Setters.Add(new Setter(Control.BorderThicknessProperty, new Thickness(0)));
        // Default presenter uses a transparent fill plus Desktop Acrylic, which reads lighter than the parent menu.
        if (maxWidth is { } width)
            style.Setters.Add(new Setter(FrameworkElement.MaxWidthProperty, width));
        return style;
    }

    private static MenuFlyoutItem CompactItem(string text) => new()
    {
        Text = text, FontSize = 12, MinHeight = 26, Padding = new Thickness(6, 3, 6, 3)
    };

    private static MenuFlyoutSubItem CompactSubItem(string text) => new()
    {
        Text = text, FontSize = 12, MinHeight = 26, Padding = new Thickness(6, 3, 6, 3)
    };

    private void PositionAndActivate(bool keepFocusOnSearch = false)
    {
        var display = DisplayArea.GetFromPoint(new PointInt32(anchorX, anchorY), DisplayAreaFallback.Nearest);
        var work = display.WorkArea;
        AppWindow.Move(new PointInt32(anchorX, anchorY));
        var scale = Math.Max(96u, GetDpiForWindow(hwnd)) / 96d;
        var width = Math.Min((int)Math.Ceiling(320 * scale), work.Width - 16);
        root.Measure(new Windows.Foundation.Size(Math.Max(100, width / scale - 2), double.PositiveInfinity));
        var height = Math.Min((int)Math.Ceiling(root.DesiredSize.Height * scale) + 2, work.Height - 16);
        var left = Math.Clamp(anchorX - width + 12, work.X + 8, work.X + work.Width - width - 8);
        var top = anchorY - height >= work.Y + 8
            ? anchorY - height
            : Math.Clamp(anchorY, work.Y + 8, work.Y + work.Height - height - 8);
        AppWindow.MoveAndResize(new RectInt32(left, top, width, height));
        HideWindowFrame();
        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000))
        {
            var radius = (int)(24 * scale);
            var region = CreateRoundRectRgn(0, 0, width + 1, height + 1, radius, radius);
            if (SetWindowRgn(hwnd, region, true) == 0) DeleteObject(region);
        }
        visible = true;
        Activate();
        SetForegroundWindow(hwnd);
        HideWindowFrame();
        DispatcherQueue.TryEnqueue(HideWindowFrame);
        if (keepFocusOnSearch) search.Focus(FocusState.Programmatic);
    }

    private void OnSearchKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Escape)
        {
            if (!string.IsNullOrEmpty(search.Text))
            {
                search.Text = "";
                e.Handled = true;
            }
            else
            {
                Hide();
                e.Handled = true;
            }
        }
    }

    private void OnKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (activeFlyout is not null) return;
        if (e.Key == VirtualKey.Escape)
        {
            if (!string.IsNullOrEmpty(search.Text))
            {
                search.Text = "";
                e.Handled = true;
                return;
            }
            Hide();
            e.Handled = true;
            return;
        }
        if (e.OriginalSource is TextBox) return;
        if (e.Key is not (VirtualKey.Down or VirtualKey.Up or VirtualKey.Home or VirtualKey.End)) return;
        var enabled = buttons.Where(b => b.IsEnabled).ToList();
        if (enabled.Count == 0) return;
        var focused = FocusManager.GetFocusedElement(items.XamlRoot);
        var index = enabled.FindIndex(b => ReferenceEquals(b, focused));
        index = e.Key switch
        {
            VirtualKey.Home => 0,
            VirtualKey.End => enabled.Count - 1,
            VirtualKey.Up => (index - 1 + enabled.Count) % enabled.Count,
            _ => (index + 1) % enabled.Count
        };
        enabled[index].Focus(FocusState.Keyboard);
        e.Handled = true;
    }

    private void HideWindowFrame()
    {
        presenter.SetBorderAndTitleBar(false, false);
        const long frameStyles = 0x00C00000 | 0x00040000; // WS_CAPTION | WS_THICKFRAME
        const long frameExStyles = 0x00000001 | 0x00000100 | 0x00000200 | 0x00020000; // DLGMODALFRAME | WINDOWEDGE | CLIENTEDGE | STATICEDGE
        var style = GetWindowLongPtr(hwnd, -16).ToInt64() & ~frameStyles;
        SetWindowLongPtr(hwnd, -16, new nint(style));
        var exStyle = GetWindowLongPtr(hwnd, -20).ToInt64() & ~frameExStyles;
        if (!Environment.GetCommandLineArgs().Contains("--preview-tray-menu"))
            exStyle = (exStyle | 0x80) & ~0x40000;
        SetWindowLongPtr(hwnd, -20, new nint(exStyle));
        SetWindowPos(hwnd, 0, 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0004 | 0x0010 | 0x0020); // NOSIZE | NOMOVE | NOZORDER | NOACTIVATE | FRAMECHANGED
        var borderNone = unchecked((int)0xFFFFFFFE); // DWMWA_COLOR_NONE
        DwmSetWindowAttribute(hwnd, 34, ref borderNone, sizeof(int));
    }

    private nint WindowSubclass(nint hWnd, uint message, nuint wParam, nint lParam, nuint id, nuint data)
    {
        // WinUI keeps a caption frame and restores WS_DLGFRAME; make the whole window client area.
        if (message == 0x0083 && wParam != 0) return 0; // WM_NCCALCSIZE
        if (message is 0x0085 or 0x0086) return message == 0x0086 ? 1 : 0; // WM_NCPAINT, WM_NCACTIVATE
        return DefSubclassProc(hWnd, message, wParam, lParam);
    }

    private void HideOnDeactivation()
    {
        if (!isTrayRightClick()) Hide();
    }

    public void Hide()
    {
        visible = false;
        activeFlyout?.Hide();
        activeFlyout = null;
        activeFlyoutAnchor = null;
        AppWindow.Hide();
    }

    public void Dispose()
    {
        disposed = true;
        visible = false;
        activeFlyout?.Hide();
        Close();
    }

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static extern nint GetWindowLongPtr(nint hwnd, int index);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] private static extern nint SetWindowLongPtr(nint hwnd, int index, nint value);
    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(nint hwnd, int attribute, ref int value, int size);
    [DllImport("user32.dll")] private static extern uint GetDpiForWindow(nint hwnd);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(nint hwnd);
    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint hwnd, out uint pid);
    [DllImport("gdi32.dll")] private static extern nint CreateRoundRectRgn(int left, int top, int right, int bottom, int width, int height);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(nint handle);
    [DllImport("user32.dll")] private static extern int SetWindowRgn(nint hwnd, nint region, bool redraw);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(nint hwnd, nint insertAfter, int x, int y, int cx, int cy, uint flags);
    private delegate nint SubclassProc(nint hWnd, uint message, nuint wParam, nint lParam, nuint id, nuint data);
    [DllImport("comctl32.dll")] private static extern bool SetWindowSubclass(nint hWnd, SubclassProc callback, nuint id, nuint data);
    [DllImport("comctl32.dll")] private static extern nint DefSubclassProc(nint hWnd, uint message, nuint wParam, nint lParam);
}
