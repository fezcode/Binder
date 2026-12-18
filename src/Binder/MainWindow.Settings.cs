using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using Binder.Core.Model;
using Binder.Core.Places;
using Binder.Core.Polish;
using Binder.Core.Settings;
using Binder.Core.Sidebar;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.System;

namespace Binder;

/// <summary>
/// Settings (⋯ menu, Ctrl+,): a window of its own (not owned by its Binder window: it moves, hides and stacks like any
/// window and has a taskbar button), laid out like the classic macOS System Preferences: a header
/// with back/forward, Show All and search; Binder's own band (About, Replace Explorer); and a grid of panes. Every
/// change applies at once and is saved; there is no OK/Cancel.
/// </summary>
public sealed partial class MainWindow
{
    private static readonly (string Name, string Hex)[] Accents =
    [
        ("Magenta", "#B8327A"), ("Blue", "#0A84FF"), ("Purple", "#BF5AF2"), ("Pink", "#FF375F"),
        ("Orange", "#FF9F0A"), ("Green", "#30D158"), ("Graphite", "#8E8E93"),
    ];

    private const string ProjectUrl = "https://github.com/fezcode/Binder";

    /// <summary>One pane: its tile (glyph on a gradient), the words search matches, and what it shows.</summary>
    private sealed record PrefPane(string Id, string Title, string Glyph, string From, string To, string Keywords, Func<MainWindow, UIElement> Build);

    private static readonly PrefPane[] BinderPanes =
    [
        new("about", "About Binder", "\uE946", "#8E8E93", "#5A5A5F", "about version tech stack licence license credits build github", w => w.AboutPane()),
        new("explorer", "Replace Explorer", "\uEC50", "#FFB340", "#E08600", "default file manager explorer win+e replace takeover restore folders drives", w => w.ExplorerPane()),
    ];

    private static readonly PrefPane[][] PaneRows =
    [
        [
            new("general", "General", "\uE713", "#9A9AA0", "#636368", "general default view selection box drag preview pane reopen last folder start home new window restore win+e open in", w => w.GeneralPane()),
            new("appearance", "Appearance", "\uE790", "#C86DFF", "#8E3BD9", "appearance theme dark light system accent colour color transparency acrylic window buttons", w => w.AppearancePane()),
            new("sidebar", "Sidebar", "\uE90C", "#5AC8FA", "#1E8FD6", "sidebar edit favorites pinned locations drives tags recents shared hide show", w => w.SidebarPane()),
            new("views", "Views", "\uF0E2", "#64D2FF", "#0A84FF", "views list columns icons size folder sizes calculate", w => w.ViewsPane()),
            new("files", "Files & Folders", "\uE8B7", "#4FA8FF", "#2F6FE0", "files folders extensions hidden files name", w => w.FilesPane()),
        ],
        [
            new("network", "Network", "\uE774", "#40D0C0", "#14967F", "network connections map drive disconnect share server", w => w.NetworkPane()),
            new("servers", "Servers", "\uE968", "#7D8CFF", "#4A55D6", "servers ssh sftp scp remote host key known_hosts", w => w.ServersPane()),
            new("terminal", "Terminal", "\uE756", "#4A4A4F", "#1C1C1E", "terminal open in terminal powershell cmd command prompt custom wt path cli command line binder command", w => w.TerminalPane()),
            new("menubar", "Menubar", "\uE700", "#FF7A6B", "#E0443A", "menubar hisashi menus hoswl", w => w.MenubarPane()),
            new("keyboard", "Keyboard", "\uE765", "#B0B0B6", "#77777D", "keyboard shortcuts keys", w => w.KeyboardPane()),
        ],
    ];

    private static IEnumerable<PrefPane> AllPanes => BinderPanes.Concat(PaneRows.SelectMany(r => r));

    private Window? prefsWindow;
    private Grid? prefsCard;
    private Microsoft.UI.Input.InputNonClientPointerSource? prefsNonClient;
    private ScrollViewer? prefsBody;
    private TextBlock? prefsTitle;
    private TextBox? prefsSearch;
    private Button? prefsBack, prefsForward;
    private readonly List<string> prefsHistory = [];
    private int prefsAt = -1;
    private readonly List<(PrefPane Pane, FrameworkElement Tile)> prefsTiles = [];

    private bool PrefsOpen => prefsWindow is not null;

    /// <summary>This window's Settings window while it is open (modals opened from Settings sit over it).</summary>
    internal Window? PrefsWindow => prefsWindow;

    /// <summary>Where Settings' own modals go: over the Settings window.</summary>
    private XamlRoot PrefsRoot => prefsCard?.XamlRoot ?? Root.XamlRoot;

    private void SettingsClick(object sender, RoutedEventArgs e) => ShowSettings();

    internal Task ShowSettingsAsync()
    {
        ShowSettings();
        return Task.CompletedTask;
    }

    /// <summary>Edit Sidebar… opens the Sidebar pane.</summary>
    internal Task EditSidebarAsync()
    {
        ShowSettings("sidebar");
        return Task.CompletedTask;
    }

    /// <summary>Opens Settings at <paramref name="pane"/> (or Show All); already open, it just goes there.</summary>
    internal void ShowSettings(string? pane = null)
    {
        bool fresh = !PrefsOpen;
        if (fresh) BuildPrefsWindow();
        if (pane is null) PrefsGo("home"); else PrefsGo(pane);
        prefsWindow!.Activate();
        if (fresh) prefsCard?.Focus(FocusState.Programmatic);
    }

    private void ClosePrefs()
    {
        if (prefsWindow is not { } w) return;
        PrefsClosed();
        w.Close();
    }

    /// <summary>The Settings window is going (its close button, Esc, or Alt+F4): forget it and save.</summary>
    private void PrefsClosed()
    {
        if (prefsWindow is null) return;
        prefsWindow = null;
        prefsCard = null;
        prefsNonClient = null;
        prefsTiles.Clear();
        prefsHistory.Clear();
        prefsAt = -1;
        SaveSettings();
    }

    /// <summary>Keys while Settings is open: Esc closes, Ctrl+, closes, Alt+arrows go back and forward. True when handled;
    /// the caller lets no other key reach the file list behind the sheet.</summary>
    private bool PrefsKey(VirtualKey key, bool ctrl, bool alt)
    {
        if (!PrefsOpen) return false;
        if (key == VirtualKey.Escape || (key == (VirtualKey)188 && ctrl)) { ClosePrefs(); return true; }
        if (alt && key == VirtualKey.Left) { PrefsStep(-1); return true; }
        if (alt && key == VirtualKey.Right) { PrefsStep(1); return true; }
        if (ctrl && key == VirtualKey.F) { prefsSearch?.Focus(FocusState.Keyboard); return true; }
        return false;
    }

    // ---- The sheet ---------------------------------------------------------------------------------------------

    private void BuildPrefsWindow()
    {
        var window = new Window { Title = "Settings - Binder" };
        var card = new Grid { Background = Res("PrefsBackground"), IsTabStop = true };
        var layout = new Grid { RowDefinitions = { new() { Height = GridLength.Auto }, new() { Height = GridLength.Auto }, new() { Height = new GridLength(1, GridUnitType.Star) } } };

        // Header: traffic lights · ‹ › · Show All · title · search
        var header = new Grid { Padding = new Thickness(18, 14, 18, 14), ColumnSpacing = 6 };
        foreach (var w in new[] { GridLength.Auto, GridLength.Auto, GridLength.Auto, GridLength.Auto, new GridLength(1, GridUnitType.Star), GridLength.Auto })
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = w });

        var lights = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(0, 0, 14, 0), VerticalAlignment = VerticalAlignment.Center };
        var close = new Button
        {
            Width = 13, Height = 13, Padding = new Thickness(0), MinWidth = 0, MinHeight = 0, CornerRadius = new CornerRadius(7),
            Background = Res("CloseButtonFill"), BorderThickness = new Thickness(0),
            Content = new FontIcon { Glyph = "\uE8BB", FontSize = 7, Foreground = Res("ButtonGlyph"), Opacity = 0 },
        };
        close.PointerEntered += (_, _) => ((FontIcon)close.Content).Opacity = 1;
        close.PointerExited += (_, _) => ((FontIcon)close.Content).Opacity = 0;
        close.Click += (_, _) => ClosePrefs();
        AutomationProperties.SetName(close, "Close Settings");
        ToolTipService.SetToolTip(close, "Close (Esc)");
        lights.Children.Add(close);
        foreach (var _ in new[] { 0, 1 })
            lights.Children.Add(new Border { Width = 13, Height = 13, CornerRadius = new CornerRadius(7), Background = Res("InactiveButtonFill") });
        header.Children.Add(lights);

        prefsBack = HeaderButton("\uE76B", "Back");
        prefsBack.Click += (_, _) => PrefsStep(-1);
        prefsForward = HeaderButton("\uE76C", "Forward");
        prefsForward.Click += (_, _) => PrefsStep(1);
        var all = HeaderButton("\uF0E2", "Show All");
        all.Click += (_, _) => PrefsGo("home");
        Grid.SetColumn(prefsBack, 1);
        Grid.SetColumn(prefsForward, 2);
        Grid.SetColumn(all, 3);
        all.Margin = new Thickness(8, 0, 6, 0);
        header.Children.Add(prefsBack);
        header.Children.Add(prefsForward);
        header.Children.Add(all);

        prefsTitle = new TextBlock
        {
            Text = "Settings", FontSize = 19, FontFamily = (FontFamily)Application.Current.Resources["UiFontSemiBold"],
            Foreground = Res("PrimaryText"), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis,
        };
        Grid.SetColumn(prefsTitle, 4);
        header.Children.Add(prefsTitle);

        prefsSearch = new TextBox { PlaceholderText = "Search", Width = 210, VerticalAlignment = VerticalAlignment.Center, CornerRadius = new CornerRadius(8) };
        AutomationProperties.SetName(prefsSearch, "Search Settings");
        prefsSearch.TextChanged += (_, _) => PrefsFilter();
        prefsSearch.KeyDown += (_, e) =>
        {
            if (e.Key != VirtualKey.Enter) return;
            if (PrefsMatches(prefsSearch.Text).FirstOrDefault() is { } hit) { PrefsGo(hit.Id); e.Handled = true; }
        };
        Grid.SetColumn(prefsSearch, 5);
        header.Children.Add(prefsSearch);
        layout.Children.Add(header);

        var line = new Border { Height = 1, Background = Res("Divider") };
        Grid.SetRow(line, 1);
        layout.Children.Add(line);

        prefsBody = new ScrollViewer { HorizontalScrollMode = ScrollMode.Disabled, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        Grid.SetRow(prefsBody, 2);
        layout.Children.Add(prefsBody);

        card.Children.Add(layout);
        card.PreviewKeyDown += (_, e) =>
        {
            bool ctrl = IsDown(VirtualKey.Control), alt = IsDown(VirtualKey.Menu);
            if (PrefsKey(e.Key, ctrl, alt)) e.Handled = true;
        };
        window.Content = card;
        prefsWindow = window;
        prefsCard = card;
        ApplyPrefsTheme();

        var presenter = Microsoft.UI.Windowing.OverlappedPresenter.Create();
        presenter.IsMaximizable = presenter.IsMinimizable = true;
        window.AppWindow.SetPresenter(presenter);
        window.ExtendsContentIntoTitleBar = true;
        window.AppWindow.TitleBar.PreferredHeightOption = Microsoft.UI.Windowing.TitleBarHeightOption.Collapsed;
        try { window.AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "Assets", "Binder.ico")); }
        catch (Exception ex) when (ex is IOException or COMException or ArgumentException) { }
        int round = 2; // DWMWCP_ROUND
        DwmSetWindowAttribute(WinRT.Interop.WindowNative.GetWindowHandle(window), 33, ref round, sizeof(int));

        // The header drags the window; its buttons and search box take clicks.
        prefsNonClient = Microsoft.UI.Input.InputNonClientPointerSource.GetForWindowId(window.AppWindow.Id);
        void Regions()
        {
            if (prefsNonClient is not { } nc || header.XamlRoot is null) return;
            double scale = header.XamlRoot.RasterizationScale;
            Windows.Graphics.RectInt32 Px(FrameworkElement e)
            {
                var r = e.TransformToVisual(card).TransformBounds(new Windows.Foundation.Rect(0, 0, e.ActualWidth, e.ActualHeight));
                return new((int)Math.Round(r.X * scale), (int)Math.Round(r.Y * scale), (int)Math.Round(r.Width * scale), (int)Math.Round(r.Height * scale));
            }
            nc.SetRegionRects(Microsoft.UI.Input.NonClientRegionKind.Caption, [Px(header)]);
            nc.SetRegionRects(Microsoft.UI.Input.NonClientRegionKind.Passthrough, [Px(lights), Px(prefsBack!), Px(prefsForward!), Px(all), Px(prefsSearch!)]);
        }
        header.SizeChanged += (_, _) => Regions();
        card.SizeChanged += (_, _) => Regions();

        // Opens centred over its Binder window, at the size of the old sheet.
        double s = Root.XamlRoot?.RasterizationScale ?? 1;
        var size = new Windows.Graphics.SizeInt32((int)(820 * s), (int)(700 * s));
        var at = AppWindow.Position;
        var outer = AppWindow.Size;
        window.AppWindow.Resize(size);
        window.AppWindow.Move(new Windows.Graphics.PointInt32(at.X + (outer.Width - size.Width) / 2, at.Y + Math.Max(0, (outer.Height - size.Height) / 2)));

        window.Closed += (_, _) => { if (prefsWindow == window) PrefsClosed(); };
        if (!prefsFollowsWindow)
        {
            prefsFollowsWindow = true;
            Closed += (_, _) => prefsWindow?.Close(); // Settings goes with its Binder window
        }
    }

    private bool prefsFollowsWindow;

    /// <summary>Keeps the Settings window looking as the sheet did: this window's theme, a dark/light frame, and the
    /// sheet's thin border drawn by the frame itself (DWMWA_BORDER_COLOR) round Windows' rounded corners.</summary>
    internal void ApplyPrefsTheme()
    {
        if (prefsWindow is not { } w || prefsCard is not { } card) return;
        card.RequestedTheme = Root.RequestedTheme;
        nint hwnd = WinRT.Interop.WindowNative.GetWindowHandle(w);
        int dark = card.ActualTheme == ElementTheme.Dark || (card.ActualTheme == ElementTheme.Default && IsDarkTheme(settings)) ? 1 : 0;
        DwmSetWindowAttribute(hwnd, 20, ref dark, sizeof(int)); // DWMWA_USE_IMMERSIVE_DARK_MODE
        if (Res("PopupBorder") is SolidColorBrush border)
        {
            var c = border.Color;
            // COLORREF is 0x00BBGGRR; the brush's alpha is mixed onto the sheet's background.
            var bg = (Res("PrefsBackground") as SolidColorBrush)?.Color ?? c;
            byte Mix(byte f, byte b) => (byte)((f * c.A + b * (255 - c.A)) / 255);
            int colorRef = Mix(c.R, bg.R) | Mix(c.G, bg.G) << 8 | Mix(c.B, bg.B) << 16;
            DwmSetWindowAttribute(hwnd, 34, ref colorRef, sizeof(int)); // DWMWA_BORDER_COLOR
        }
    }


    private Button HeaderButton(string glyph, string name)
    {
        var b = new Button
        {
            Width = 32, Height = 30, Padding = new Thickness(0), Background = Res("TransparentBrush"), BorderThickness = new Thickness(0),
            CornerRadius = new CornerRadius(7),
        };
        Controls.SteadyHover.Apply(b, new Border { CornerRadius = new CornerRadius(7), Child = new FontIcon { Glyph = glyph, FontSize = 14 } },
            Res("PillHover"), Res("SidebarSelected"));
        AutomationProperties.SetName(b, name);
        ToolTipService.SetToolTip(b, name);
        return b;
    }

    private void PrefsGo(string id)
    {
        if (prefsAt >= 0 && prefsHistory[prefsAt] == id) { ShowPrefsPage(id); return; }
        if (prefsAt < prefsHistory.Count - 1) prefsHistory.RemoveRange(prefsAt + 1, prefsHistory.Count - prefsAt - 1);
        prefsHistory.Add(id);
        prefsAt = prefsHistory.Count - 1;
        ShowPrefsPage(id);
    }

    private void PrefsStep(int by)
    {
        int to = prefsAt + by;
        if (to < 0 || to >= prefsHistory.Count) return;
        prefsAt = to;
        ShowPrefsPage(prefsHistory[to]);
    }

    private void ShowPrefsPage(string id)
    {
        if (prefsBody is null || prefsTitle is null) return;
        var pane = AllPanes.FirstOrDefault(p => p.Id == id);
        prefsTitle.Text = pane?.Title ?? "Settings";
        prefsTiles.Clear();
        prefsBody.Content = pane is null ? PrefsHome() : pane.Build(this);
        prefsBody.ChangeView(null, 0, null, disableAnimation: true);
        if (prefsBack is not null) prefsBack.IsEnabled = prefsAt > 0;
        if (prefsForward is not null) prefsForward.IsEnabled = prefsAt < prefsHistory.Count - 1;
        if (pane is null) PrefsFilter();
        FitPrefs();
    }

    /// <summary>Like the sheet it was, the window's height follows the page (360 to 700), its width stays the user's.</summary>
    private void FitPrefs()
    {
        if (prefsWindow is not { } w || prefsCard is not { } card || card.Children.FirstOrDefault() is not FrameworkElement layout) return;
        card.DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            if (prefsWindow != w || card.XamlRoot is null) return;
            double scale = card.XamlRoot.RasterizationScale;
            var client = w.AppWindow.ClientSize;
            layout.Measure(new Windows.Foundation.Size(client.Width / scale, double.PositiveInfinity));
            double dip = Math.Clamp(layout.DesiredSize.Height, 360, 700);
            int frame = w.AppWindow.Size.Height - client.Height;
            int height = (int)Math.Ceiling(dip * scale) + frame;
            if (Math.Abs(height - w.AppWindow.Size.Height) > 1) w.AppWindow.Resize(new Windows.Graphics.SizeInt32(w.AppWindow.Size.Width, height));
        });
    }

    private IEnumerable<PrefPane> PrefsMatches(string query)
    {
        var words = query.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (words.Length == 0) return [];
        return AllPanes.Where(p => words.All(w => p.Title.Contains(w, StringComparison.OrdinalIgnoreCase) || p.Keywords.Contains(w, StringComparison.OrdinalIgnoreCase)));
    }

    /// <summary>Searching dims the panes that don't match, as System Preferences does; typing in a pane goes back to all of them.</summary>
    private void PrefsFilter()
    {
        string q = prefsSearch?.Text ?? "";
        if (q.Length > 0 && prefsTiles.Count == 0 && prefsAt >= 0 && prefsHistory[prefsAt] != "home") { PrefsGo("home"); return; }
        var hits = PrefsMatches(q).ToHashSet();
        foreach (var (pane, tile) in prefsTiles) tile.Opacity = q.Length == 0 || hits.Contains(pane) ? 1 : 0.25;
    }

    // ---- Show All ----------------------------------------------------------------------------------------------

    private UIElement PrefsHome()
    {
        var page = new StackPanel();

        // Binder's own band, where System Preferences shows the Apple ID.
        var me = new Grid { Padding = new Thickness(30, 22, 26, 22), ColumnSpacing = 18 };
        me.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        me.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        me.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        me.Children.Add(AppIcon(76));
        var who = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Spacing = 3 };
        who.Children.Add(new TextBlock { Text = "Binder", FontSize = 26, FontFamily = Font("UiFontSemiBold"), Foreground = Res("PrimaryText") });
        who.Children.Add(new TextBlock { Text = $"Version {AppVersion.Number} · A calm, Finder-style file manager for Windows", Foreground = Res("SecondaryText"), TextWrapping = TextWrapping.Wrap });
        Grid.SetColumn(who, 1);
        me.Children.Add(who);
        var mine = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
        foreach (var p in BinderPanes) mine.Children.Add(Tile(p));
        Grid.SetColumn(mine, 2);
        me.Children.Add(mine);
        page.Children.Add(me);

        bool band = true;
        foreach (var row in PaneRows)
        {
            page.Children.Add(new Border { Height = 1, Background = Res("Divider") });
            var tiles = new VariableSizedWrapGrid { Orientation = Orientation.Horizontal, ItemWidth = 112, ItemHeight = 112, HorizontalAlignment = HorizontalAlignment.Left };
            foreach (var p in row) tiles.Children.Add(Tile(p));
            page.Children.Add(new Border { Background = band ? Res("PrefsBand") : Res("PrefsBackground"), Padding = new Thickness(22, 16, 22, 16), Child = tiles });
            band = !band;
        }
        return page;
    }

    private FrameworkElement Tile(PrefPane p)
    {
        var stack = new StackPanel { Spacing = 7, HorizontalAlignment = HorizontalAlignment.Center };
        stack.Children.Add(PaneIcon(p, 50));
        stack.Children.Add(new TextBlock
        {
            Text = p.Title, FontSize = 12.5, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, MaxLines = 2,
            Foreground = Res("SecondaryText"), HorizontalAlignment = HorizontalAlignment.Center, MaxWidth = 96,
        });
        var tile = new Button
        {
            Width = 104, Height = 104, Padding = new Thickness(0),
            Background = Res("TransparentBrush"), BorderThickness = new Thickness(0), CornerRadius = new CornerRadius(12),
        };
        Controls.SteadyHover.Apply(tile, new Border { CornerRadius = new CornerRadius(12), Padding = new Thickness(4, 8, 4, 4), Child = stack },
            Res("PillHover"), Res("SidebarSelected"));
        AutomationProperties.SetName(tile, p.Title);
        tile.Click += (_, _) => PrefsGo(p.Id);
        prefsTiles.Add((p, tile));
        return tile;
    }

    /// <summary>A pane's icon: a white glyph on a rounded gradient square.</summary>
    private static Border PaneIcon(PrefPane p, double size) => new()
    {
        Width = size, Height = size, CornerRadius = new CornerRadius(size * 0.24),
        Background = new LinearGradientBrush
        {
            StartPoint = new Windows.Foundation.Point(0, 0), EndPoint = new Windows.Foundation.Point(0, 1),
            GradientStops = { new GradientStop { Color = ParseHex(p.From), Offset = 0 }, new GradientStop { Color = ParseHex(p.To), Offset = 1 } },
        },
        Child = new FontIcon { Glyph = p.Glyph, FontSize = size * 0.48, Foreground = new SolidColorBrush(Microsoft.UI.Colors.White) },
    };

    private static Image AppIcon(double size) => new()
    {
        Width = size, Height = size, VerticalAlignment = VerticalAlignment.Center,
        Source = new BitmapImage(new Uri(Path.Combine(AppContext.BaseDirectory, "Assets", "Binder.png"))),
    };

    // ---- Building blocks for panes -----------------------------------------------------------------------------

    private static Brush Res(string key) => (Brush)Application.Current.Resources[key];
    private static FontFamily Font(string key) => (FontFamily)Application.Current.Resources[key];

    /// <summary>A pane: its icon and title, a line about it, then its groups.</summary>
    private StackPanel Pane(string id, string about)
    {
        var p = AllPanes.First(x => x.Id == id);
        var page = new StackPanel { Padding = new Thickness(30, 22, 30, 30), Spacing = 20 };
        var head = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 14 };
        head.Children.Add(PaneIcon(p, 44));
        head.Children.Add(new TextBlock { Text = about, Foreground = Res("SecondaryText"), TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, MaxWidth = 600 });
        page.Children.Add(head);
        return page;
    }

    /// <summary>A titled rounded group of rows, separated by hairlines.</summary>
    private static StackPanel Group(string? title, params UIElement[] rows)
    {
        var group = new StackPanel { Spacing = 7 };
        if (title is not null)
            group.Children.Add(new TextBlock { Text = title, FontSize = 12, FontFamily = Font("UiFontSemiBold"), Foreground = Res("SecondaryText"), Margin = new Thickness(4, 0, 0, 0) });
        var list = new StackPanel();
        for (int i = 0; i < rows.Length; i++)
        {
            if (i > 0) list.Children.Add(new Border { Height = 1, Background = Res("Divider"), Margin = new Thickness(14, 0, 0, 0) });
            list.Children.Add(rows[i]);
        }
        group.Children.Add(new Border
        {
            Background = Res("CardBackground"), BorderBrush = Res("PopupBorder"), BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10), Child = list,
        });
        return group;
    }

    /// <summary>A row: title and an optional line under it on the left, the control on the right.</summary>
    private static Grid Row(string title, string? detail, UIElement? control)
    {
        var row = new Grid { Padding = new Thickness(14, 10, 14, 10), ColumnSpacing = 16, MinHeight = 46 };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Spacing = 2 };
        text.Children.Add(new TextBlock { Text = title, Foreground = Res("PrimaryText"), TextWrapping = TextWrapping.Wrap });
        if (detail is not null) text.Children.Add(new TextBlock { Text = detail, FontSize = 12, Foreground = Res("SecondaryText"), TextWrapping = TextWrapping.Wrap });
        row.Children.Add(text);
        if (control is FrameworkElement fe)
        {
            fe.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(fe, 1);
            row.Children.Add(fe);
            AutomationProperties.SetName(fe, title);
        }
        return row;
    }

    private static ToggleSwitch Switch(bool on, Action<bool> changed)
    {
        var s = new ToggleSwitch { IsOn = on, OnContent = "", OffContent = "", MinWidth = 0, Margin = new Thickness(0, -8, -10, -8) };
        // On is the accent colour with a white knob, as on macOS (the default here came out grey).
        foreach (var key in new[] { "ToggleSwitchFillOn", "ToggleSwitchFillOnPointerOver", "ToggleSwitchFillOnPressed" }) s.Resources[key] = Res("AccentBrush");
        foreach (var key in new[] { "ToggleSwitchKnobFillOn", "ToggleSwitchKnobFillOnPointerOver", "ToggleSwitchKnobFillOnPressed" }) s.Resources[key] = new SolidColorBrush(Microsoft.UI.Colors.White);
        foreach (var key in new[] { "ToggleSwitchStrokeOn", "ToggleSwitchStrokeOnPointerOver", "ToggleSwitchStrokeOnPressed" }) s.Resources[key] = Res("AccentBrush");
        s.Toggled += (_, _) => changed(s.IsOn);
        return s;
    }

    private static ComboBox Choice(IEnumerable<string> items, int selected, Action<int> changed, double width = 190)
    {
        var c = new ComboBox { ItemsSource = items.ToList(), SelectedIndex = selected, Width = width };
        c.SelectionChanged += (_, _) => { if (c.SelectedIndex >= 0) changed(c.SelectedIndex); };
        return c;
    }

    /// <summary>A push button that looks like one: a pill with a border.</summary>
    private static Button PrefButton(string text) => new()
    {
        Content = text, Background = Res("PillBackground"), BorderBrush = Res("PillBorder"), BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(8), Padding = new Thickness(14, 5, 14, 6),
    };

    private static TextBlock Note(string text) => new() { Text = text, FontSize = 12, Foreground = Res("SecondaryText"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(4, 0, 4, 0) };

    // ---- Panes -------------------------------------------------------------------------------------------------

    private UIElement GeneralPane()
    {
        var page = Pane("general", "How folders open and how selecting works.");
        page.Children.Add(Group("Opening folders",
            Row("New windows open in", "Where a new Binder window and Win+E start. If the folder goes missing, your home folder opens.",
                HomeFolderChoice()),
            Row("Reopen the last folder", "A new Binder window opens where you left off instead of the folder above.",
                Switch(settings.ReopenLastFolder, on => { settings.SetReopenLastFolder(on, CurrentKind == LocationKind.Search ? null : tree.Folder); SaveSettings(); })),
            Row("Default view", "For folders you haven't given a view of their own (Ctrl+1 to Ctrl+4 switch).",
                Choice(Enum.GetNames<ViewMode>(), (int)settings.View, i =>
                {
                    settings.View = (ViewMode)i;
                    SaveSettings();
                    if (tree.Folder is { } shown && !settings.HasOwnView(shown)) ApplyView(settings.View, save: false);
                })),
            Row("Sizes", "Decimal counts 1 KB as 1000 bytes, like a Mac and drive makers. Binary counts 1 KB as 1024 bytes, like File Explorer, so a drive shows the same numbers as there.",
                Choice(["Decimal", "Binary, like Explorer"], settings.BinarySizes ? 1 : 0, i => { settings.BinarySizes = i == 1; SaveSettings(); App.Current.SizesChanged(); })),
            Row("Show the preview pane", "A large preview and details of the selected item on the right (Ctrl+Shift+P).",
                Switch(settings.ShowPreviewPane, SetPreviewPane))));
        page.Children.Add(Group("Selecting",
            Row("Typing letters", "Type the name: letters typed quickly spell the start of a name (\"wo\" finds Workhammer), and the same letter again goes to the next match. First letter only: every key jumps to the next item starting with it.",
                Choice(["Type the name", "First letter only"], (int)settings.TypeAhead, i => { settings.TypeAhead = (Binder.Core.Model.TypeAheadMode)i; SaveSettings(); })),
            Row("Box select on items", "Start a selection box on top of items too, not only in empty space. Items can't be dragged while this is on (the button at the bottom right does the same).",
                Switch(settings.BoxSelectOnItems, on => { settings.BoxSelectOnItems = on; SaveSettings(); ApplyBoxSelectOnItems(on); }))));
        return page;
    }

    /// <summary>Settings > General's "New windows open in": common places, a folder chosen before, and "Other Folder…".</summary>
    private ComboBox HomeFolderChoice()
    {
        var box = new ComboBox { Width = 190 };
        AutomationProperties.SetName(box, "New windows open in");
        List<string?> targets = [];
        bool filling = false;

        void Fill()
        {
            filling = true;
            var places = new List<(string? Path, string Name)>
            {
                (null, "Home"), (Location.ThisPc, "This PC"), (Binder.Core.Shell.KnownFolders.Desktop, "Desktop"),
                (Binder.Core.Shell.KnownFolders.Documents, "Documents"), (Binder.Core.Shell.KnownFolders.Downloads, "Downloads"),
            };
            string? chosen = settings.HomeFolder;
            if (chosen is not null && !places.Any(p => string.Equals(p.Path, chosen, StringComparison.OrdinalIgnoreCase)))
                places.Add((chosen, Path.GetFileName(chosen.TrimEnd('\\')) is { Length: > 0 } n ? n : chosen));
            targets = [.. places.Select(p => p.Path)];
            box.ItemsSource = places.Select(p => p.Name).Append("Other Folder…").ToList();
            box.SelectedIndex = Math.Max(0, targets.FindIndex(t => string.Equals(t, chosen, StringComparison.OrdinalIgnoreCase)));
            ToolTipService.SetToolTip(box, chosen ?? Binder.Core.Shell.KnownFolders.Home);
            filling = false;
        }

        box.SelectionChanged += async (_, _) =>
        {
            if (filling || box.SelectedIndex < 0) return;
            if (box.SelectedIndex < targets.Count)
            {
                settings.HomeFolder = targets[box.SelectedIndex];
                SaveSettings();
                ToolTipService.SetToolTip(box, settings.HomeFolder ?? Binder.Core.Shell.KnownFolders.Home);
                return;
            }
            var picker = new Windows.Storage.Pickers.FolderPicker { SuggestedStartLocation = Windows.Storage.Pickers.PickerLocationId.ComputerFolder };
            picker.FileTypeFilter.Add("*");
            WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(this));
            Windows.Storage.StorageFolder? folder = null;
            try { folder = await picker.PickSingleFolderAsync(); }
            catch (Exception e) when (e is COMException or UnauthorizedAccessException) { }
            if (folder?.Path is { Length: > 0 } path)
            {
                settings.HomeFolder = path;
                SaveSettings();
            }
            Fill();
        };
        Fill();
        return box;
    }

    private UIElement AppearancePane()
    {
        var page = Pane("appearance", "Theme, accent colour, transparency and the window buttons.");

        var themes = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 14 };
        var themeButtons = new List<Button>();
        foreach (var (choice, name, back, bar) in new[] { (ThemeChoice.Dark, "Dark", "#1E1E20", "#2C2C2E"), (ThemeChoice.Light, "Light", "#FFFFFF", "#E6E6E9"), (ThemeChoice.System, "Auto", "#1E1E20", "#E6E6E9") })
        {
            var preview = new Grid { Width = 76, Height = 50 };
            preview.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(24) });
            preview.ColumnDefinitions.Add(new ColumnDefinition());
            var side = new Border { Background = new SolidColorBrush(ParseHex(bar)), CornerRadius = new CornerRadius(6, 0, 0, 6) };
            var main = new Border { Background = new SolidColorBrush(ParseHex(choice == ThemeChoice.System ? "#FFFFFF" : back)), CornerRadius = new CornerRadius(0, 6, 6, 0) };
            if (choice == ThemeChoice.System) side.Background = new SolidColorBrush(ParseHex("#2C2C2E"));
            Grid.SetColumn(main, 1);
            preview.Children.Add(side);
            preview.Children.Add(main);
            var content = new StackPanel { Spacing = 6 };
            content.Children.Add(new Border { CornerRadius = new CornerRadius(7), BorderThickness = new Thickness(1), BorderBrush = Res("PopupBorder"), Child = preview });
            content.Children.Add(new TextBlock { Text = name, FontSize = 12, HorizontalAlignment = HorizontalAlignment.Center, Foreground = Res("PrimaryText") });
            var b = new Button { Content = content, Padding = new Thickness(6), Background = Res("TransparentBrush"), CornerRadius = new CornerRadius(10), Tag = choice };
            AutomationProperties.SetName(b, name + " theme");
            b.Click += (_, _) =>
            {
                settings.Theme = choice;
                SaveSettings();
                App.Current.ApplyTheme();
                Mark();
            };
            themeButtons.Add(b);
            themes.Children.Add(b);
        }
        void Mark()
        {
            foreach (var b in themeButtons)
            {
                bool on = (ThemeChoice)b.Tag == settings.Theme;
                b.BorderBrush = on ? Res("AccentBrush") : Res("TransparentBrush");
                b.BorderThickness = new Thickness(2);
            }
        }
        Mark();

        var swatches = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        bool IsPreset(string hex) => Accents.Any(a => string.Equals(a.Hex, hex, StringComparison.OrdinalIgnoreCase));
        // The custom swatch shows the chosen colour as a dot in the middle of its rainbow ring.
        var customDot = new Microsoft.UI.Xaml.Shapes.Ellipse
        {
            Width = 12, Height = 12, Fill = new SolidColorBrush(ParseHex(settings.Accent)), IsHitTestVisible = false,
            Visibility = IsPreset(settings.Accent) ? Visibility.Collapsed : Visibility.Visible,
        };
        foreach (var (name, hex) in Accents)
        {
            var swatch = new Button
            {
                Width = 24, Height = 24, MinWidth = 0, MinHeight = 0, Padding = new Thickness(0), CornerRadius = new CornerRadius(12),
                Background = new SolidColorBrush(ParseHex(hex)), BorderBrush = Res("PrimaryText"),
                BorderThickness = new Thickness(string.Equals(settings.Accent, hex, StringComparison.OrdinalIgnoreCase) ? 2 : 0),
            };
            ToolTipService.SetToolTip(swatch, name);
            AutomationProperties.SetName(swatch, name);
            swatch.Click += (_, _) =>
            {
                settings.Accent = hex;
                ApplyAccent(hex);
                SaveSettings();
                foreach (var s in swatches.Children.OfType<Button>()) s.BorderThickness = new Thickness(s == swatch ? 2 : 0);
                customDot.Visibility = Visibility.Collapsed;
                Mark();
            };
            swatches.Children.Add(swatch);
        }
        swatches.Children.Add(CustomAccentSwatch(swatches, customDot, IsPreset(settings.Accent), Mark));

        page.Children.Add(Group("Look",
            Row("Appearance", "Auto follows Windows' light or dark mode.", themes),
            Row("Accent colour", "Selection, focus and the selection box.", swatches)));

        var windowClear = TransparencySlider(settings.WindowTransparency, v => settings.WindowTransparency = v);
        var sidebarClear = TransparencySlider(settings.SidebarTransparency, v => settings.SidebarTransparency = v);
        void Sync() => windowClear.IsEnabled = sidebarClear.IsEnabled = !settings.ReduceTransparency;
        Sync();
        page.Children.Add(Group("Transparency",
            Row("Reduce transparency", "A plain solid window instead of acrylic.", Switch(settings.ReduceTransparency, on =>
            {
                settings.ReduceTransparency = on;
                SaveSettings();
                App.Current.ApplyTheme();
                Sync();
            })),
            Row("Window", "How much of the desktop shows through.", windowClear),
            Row("Sidebar", "How see-through the sidebar is.", sidebarClear)));

        page.Children.Add(Group("Window",
            Row("Window buttons", "Mac-style circles on the left or right, or Windows' own minimise, maximise and close.",
                Choice(["Left", "Right", "Windows style"], (int)settings.WindowButtons, i => ApplyWindowButtonsPosition((WindowButtonsPosition)i)))));
        return page;
    }

    /// <summary>
    /// "Custom colour…": a rainbow swatch that opens a colour wheel (hue ring, saturation and brightness, a hex field).
    /// The accent follows the wheel as you drag, and is saved once you pause.
    /// </summary>
    private Button CustomAccentSwatch(StackPanel swatches, Microsoft.UI.Xaml.Shapes.Ellipse dot, bool presetChosen, Action marked)
    {
        var rainbow = new LinearGradientBrush { StartPoint = new Windows.Foundation.Point(0, 0), EndPoint = new Windows.Foundation.Point(1, 1) };
        foreach (var (hex, at) in new[] { ("#FF3B30", 0.0), ("#FF9500", 0.17), ("#FFCC00", 0.33), ("#34C759", 0.5), ("#32ADE6", 0.67), ("#007AFF", 0.83), ("#AF52DE", 1.0) })
            rainbow.GradientStops.Add(new GradientStop { Color = ParseHex(hex), Offset = at });
        var custom = new Button
        {
            Width = 24, Height = 24, MinWidth = 0, MinHeight = 0, Padding = new Thickness(0), CornerRadius = new CornerRadius(12),
            Background = rainbow, BorderBrush = Res("PrimaryText"), BorderThickness = new Thickness(presetChosen ? 0 : 2), Content = dot,
        };
        ToolTipService.SetToolTip(custom, "Custom colour…");
        AutomationProperties.SetName(custom, "Custom colour");

        var picker = new ColorPicker
        {
            ColorSpectrumShape = ColorSpectrumShape.Ring, IsAlphaEnabled = false, IsMoreButtonVisible = false,
            IsColorChannelTextInputVisible = false, IsHexInputVisible = true, IsColorPreviewVisible = true, IsColorSliderVisible = true,
            Color = ParseHex(settings.Accent), Width = 300,
        };
        var save = DispatcherQueue.CreateTimer();
        save.Interval = TimeSpan.FromMilliseconds(400);
        save.IsRepeating = false;
        save.Tick += (_, _) => SaveSettings();
        bool syncing = false; // the wheel set from the current accent (opening the flyout) isn't a choice
        picker.ColorChanged += (_, e) =>
        {
            if (syncing) return;
            string hex = $"#{e.NewColor.R:X2}{e.NewColor.G:X2}{e.NewColor.B:X2}";
            settings.Accent = hex;
            ApplyAccent(hex);
            dot.Fill = new SolidColorBrush(e.NewColor);
            dot.Visibility = Visibility.Visible;
            foreach (var s in swatches.Children.OfType<Button>()) s.BorderThickness = new Thickness(s == custom ? 2 : 0);
            marked();
            save.Stop(); save.Start();
        };

        var panel = new StackPanel { Spacing = 12, Padding = new Thickness(6), Width = 316 }; // fixed, so the flyout never scrolls sideways
        panel.Children.Add(new TextBlock { Text = "Custom accent colour", FontFamily = Font("UiFontSemiBold"), Foreground = Res("PrimaryText") });
        panel.Children.Add(picker);
        panel.Children.Add(Note("Very light colours get dark text on selected rows, so names stay readable."));
        var flyout = new Flyout { Content = panel, Placement = Microsoft.UI.Xaml.Controls.Primitives.FlyoutPlacementMode.Bottom };
        flyout.Opening += (_, _) => { syncing = true; picker.Color = ParseHex(settings.Accent); syncing = false; };
        flyout.Closed += (_, _) => { save.Stop(); SaveSettings(); };
        custom.Flyout = flyout;
        return custom;
    }

    private UIElement SidebarPane()
    {
        var page = Pane("sidebar", "Choose what the sidebar shows. Changes appear in the sidebar straight away.");
        var loading = Note("Looking at your drives…");
        page.Children.Add(loading);
        _ = FillSidebarPaneAsync(page, loading);
        return page;
    }

    private async Task FillSidebarPaneAsync(StackPanel page, UIElement loading)
    {
        var hideable = await Task.Run(() => SidebarModel.Hideable(DriveInfo.GetDrives()));
        page.Children.Remove(loading);
        var hidden = new HashSet<string>(settings.HiddenSidebarItems, StringComparer.OrdinalIgnoreCase);
        var switches = new List<(ToggleSwitch Switch, string Path)>();

        void SaveHidden()
        {
            settings.HiddenSidebarItems = [.. hidden];
            SaveSettings();
            RebuildSidebar();
        }

        // Pins and favorites: turning one off takes it out; turning it back on puts it back where it was.
        var pins = settings.Pinned.ToList();
        if (pins.Count > 0)
        {
            var kept = pins.ToHashSet(StringComparer.OrdinalIgnoreCase);
            page.Children.Add(Group("Pinned", pins.Select(p => (UIElement)Row(SidebarModel.FavoriteTitle(p), p, Switch(true, on =>
            {
                if (on) kept.Add(p); else kept.Remove(p);
                settings.Pinned = pins.Where(kept.Contains).ToList();
                SaveSettings();
                RebuildSidebar();
            }))).ToArray()));
        }
        var favorites = CurrentFavorites();
        var keptFavs = favorites.ToHashSet(StringComparer.OrdinalIgnoreCase);
        page.Children.Add(Group("Favorites", favorites.Select(f => (UIElement)Row(SidebarModel.FavoriteTitle(f), null, Switch(true, on =>
        {
            if (on) keptFavs.Add(f); else keptFavs.Remove(f);
            settings.Favorites = favorites.Where(keptFavs.Contains).ToList();
            SaveSettings();
            RebuildSidebar();
        }))).ToArray()));

        foreach (var section in hideable)
        {
            var rows = section.Items.Select(item =>
            {
                var s = Switch(!hidden.Contains(item.Path), on =>
                {
                    if (on) hidden.Remove(item.Path); else hidden.Add(item.Path);
                    SaveHidden();
                });
                switches.Add((s, item.Path));
                return (UIElement)Row(item.Title, null, s);
            }).ToArray();
            if (rows.Length > 0) page.Children.Add(Group(section.Title.Length > 0 ? section.Title : "Recents and Shared", rows));
        }

        var reset = PrefButton("Show everything again");
        reset.Click += (_, _) =>
        {
            hidden.Clear();
            foreach (var (s, _) in switches) s.IsOn = true;
            SaveHidden();
        };
        page.Children.Add(new StackPanel { Spacing = 8, Children = { Note("Pin a folder by right-clicking it and choosing Pin to Sidebar; drag sidebar items to reorder them."), reset } });
    }

    private UIElement ViewsPane()
    {
        var page = Pane("views", "What the List view shows and how Icons look.");
        page.Children.Add(Group("List view columns",
            new UIElement[] { Row("Name", "Always shown.", null) }
                .Concat(ListColumns.All.Select(c => (UIElement)Row(ListColumns.Title(c), null, Switch(settings.ListColumns.Contains(c), on =>
                {
                    if (settings.ListColumns.Contains(c) != on) SetListColumns(ListColumns.Toggle(settings.ListColumns, c));
                })))).ToArray()));

        var size = new Slider { Minimum = BinderSettings.MinIconSize, Maximum = BinderSettings.MaxIconSize, StepFrequency = 4, Value = settings.IconSize, Width = 220 };
        size.ValueChanged += (_, e) => IconSizeSlider.Value = e.NewValue; // the Icons view's own slider applies and saves it
        page.Children.Add(Group("Icons view",
            Row("Icon size", "Also on the slider at the bottom of the Icons view.", size)));
        page.Children.Add(Group("Sizes",
            Row("Calculate all sizes", "Folders show the total size of what's inside them (worked out in the background).",
                Switch(settings.CalculateFolderSizes, SetCalculateSizes))));
        return page;
    }

    private UIElement FilesPane()
    {
        var page = Pane("files", "How file names are shown and which files appear.");
        page.Children.Add(Group("Names and files",
            Row("Show filename extensions", "\"report.pdf\" rather than \"report\". Renaming always keeps the extension you see.",
                Switch(settings.ShowExtensions, SetShowExtensions)),
            Row("Show hidden files", "Files and folders marked hidden or system appear dimmed (Ctrl+Shift+.).",
                Switch(settings.ShowHidden, SetShowHidden))));
        return page;
    }

    [DllImport("mpr.dll")] private static extern int WNetConnectionDialog(nint hwnd, uint type);
    [DllImport("mpr.dll")] private static extern int WNetDisconnectDialog(nint hwnd, uint type);

    private UIElement NetworkPane()
    {
        var page = Pane("network", "Network places and mapped network drives.");
        var hidden = new HashSet<string>(settings.HiddenSidebarItems, StringComparer.OrdinalIgnoreCase);
        void Show(string path, bool on)
        {
            if (on) hidden.Remove(path); else hidden.Add(path);
            settings.HiddenSidebarItems = [.. hidden];
            SaveSettings();
            RebuildSidebar();
        }

        var open = PrefButton("Open Network");
        open.Click += (_, _) => { ClosePrefs(); NavigateTo(Location.Network); Activate(); };
        page.Children.Add(Group("Sidebar",
            Row("Show Network in the sidebar", "Computers and shares on your network.", Switch(!hidden.Contains(Location.Network), on => Show(Location.Network, on))),
            Row("Browse the network", null, open)));

        var drivesHost = new StackPanel();
        page.Children.Add(drivesHost);
        void FillDrives()
        {
            drivesHost.Children.Clear();
            var drives = DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Network).ToList();
            var rows = drives.Select(d => (UIElement)Row(d.Name.TrimEnd('\\'), ShareOf(d.Name), Switch(!hidden.Contains(d.Name), on => Show(d.Name, on)))).ToList();
            if (rows.Count == 0) rows.Add(Row("No network drives are connected", "Map one to give a shared folder a drive letter.", null));
            drivesHost.Children.Add(Group("Network drives (switch: show in the sidebar)", [.. rows]));
        }
        FillDrives();

        nint hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
        var map = PrefButton("Map Network Drive…");
        map.Click += (_, _) => { WNetConnectionDialog(hwnd, 1 /* RESOURCETYPE_DISK */); FillDrives(); RebuildSidebar(); };
        var disconnect = PrefButton("Disconnect Network Drive…");
        disconnect.Click += (_, _) => { WNetDisconnectDialog(hwnd, 1); FillDrives(); RebuildSidebar(); };
        page.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { map, disconnect } });
        return page;
    }

    [DllImport("mpr.dll", CharSet = CharSet.Unicode)] private static extern int WNetGetConnection(string local, System.Text.StringBuilder remote, ref int length);

    /// <summary>The share a mapped drive points at (\\server\share), or null.</summary>
    private static string? ShareOf(string root)
    {
        var sb = new System.Text.StringBuilder(512);
        int len = sb.Capacity;
        return WNetGetConnection(root.TrimEnd('\\'), sb, ref len) == 0 ? sb.ToString() : null;
    }

    private UIElement TerminalPane()
    {
        var page = Pane("terminal", "What Open in Terminal starts. The folder is the working directory and is also in the BINDER_PATH variable.");
        var command = new TextBox
        {
            Text = settings.TerminalCommand ?? "", PlaceholderText = "\"C:\\Tools\\alacritty.exe\" --working-directory {path}",
            FontFamily = new FontFamily("Cascadia Mono, Consolas"), Width = 380,
        };
        var check = Note("");
        var customRow = Row("Custom command", "{path} is the folder, passed as one argument.", command);
        void CheckTerminal()
        {
            bool custom = settings.Terminal == Binder.Core.Shell.TerminalChoice.Custom;
            customRow.Visibility = check.Visibility = custom ? Visibility.Visible : Visibility.Collapsed;
            if (string.IsNullOrWhiteSpace(command.Text)) { check.Text = "Empty: Windows Terminal is used."; return; }
            check.Text = Binder.Core.Shell.Terminal.TryCommand(Binder.Core.Shell.TerminalChoice.Custom, command.Text, @"C:\Example Folder", out _, out var problem)
                ? "OK. Use $env:BINDER_PATH (PowerShell), \"!BINDER_PATH!\" (cmd) or \"$BINDER_PATH\" (bash) inside shell code."
                : "Can't use this: " + problem;
        }
        command.TextChanged += (_, _) => { settings.TerminalCommand = command.Text; CheckTerminal(); };
        command.LostFocus += (_, _) => SaveSettings();
        page.Children.Add(Group("Terminal",
            Row("Open in Terminal uses", null, Choice(Enum.GetValues<Binder.Core.Shell.TerminalChoice>().Select(Binder.Core.Shell.Terminal.Title), (int)settings.Terminal, i =>
            {
                settings.Terminal = (Binder.Core.Shell.TerminalChoice)i;
                SaveSettings();
                CheckTerminal();
            }, 220)),
            customRow));
        page.Children.Add(check);
        CheckTerminal();

        var cliPath = new Binder.Core.Shell.CommandLinePath(Binder.Core.Shell.CommandLinePath.DefaultBinFolder);
        bool installed = File.Exists(Path.Combine(cliPath.BinFolder, "binder.cmd"));
        bool cliOn = false;
        try { cliOn = cliPath.IsOn; } catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException) { }
        ToggleSwitch? cliSwitch = null;
        cliSwitch = Switch(cliOn, on =>
        {
            try
            {
                if (on) cliPath.Add(); else cliPath.Remove();
                ShowBanner(on ? "Open a new terminal and type binder (or binder . for the current folder)." : "binder is no longer on your PATH.");
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
            {
                ShowBanner("Couldn't change your PATH: " + ex.Message);
            }
        });
        cliSwitch.IsEnabled = installed;
        page.Children.Add(Group("Command line",
            Row("Add binder to PATH", "Type binder in any terminal to open a window, binder . for the current folder, or binder followed by a path.", cliSwitch)));
        page.Children.Add(Note(installed
            ? $"Only your own PATH changes (no administrator rights): it gets {ShortPath(cliPath.BinFolder)}, which holds just the binder command. Terminals that are already open need restarting."
            : "This copy of Binder has no binder command beside it. Install Binder with its installer to use it."));
        return page;
    }

    private UIElement ServersPane()
    {
        var page = Pane("servers", "Browse and copy files on SSH servers (SFTP).");
        var listHost = new StackPanel { Spacing = 10 };

        ToggleSwitch? toggle = null;
        bool reverting = false;
        toggle = Switch(settings.ServersEnabled, on =>
        {
            if (reverting) return;
            _ = SetServersAsync(on);
        });
        async Task SetServersAsync(bool on)
        {
            if (!on && RemoteGate.Busy)
            {
                bool stop = await Binder.Operations.Dialogs.Create(PrefsRoot, "Stop the transfer and turn off Servers?",
                    "A copy or move with a server is still running. Turning Servers off stops it; what was already done stays done.",
                    glyph: "\uE7BA", danger: true, accept: "Stop and Turn Off").ShowAsync();
                if (!stop) { reverting = true; toggle!.IsOn = true; reverting = false; return; }
            }
            settings.ServersEnabled = on;
            SaveSettings();
            if (!on) await RemoteGate.TurnOffAsync();
            App.Current.ServersChanged();
            FillList();
        }
        page.Children.Add(Group(null,
            Row("Use servers", "When off, Binder loads no SSH code and makes no connections. Your saved servers are kept.", toggle),
            Row("Show thumbnails of pictures on servers", "Binder downloads each picture (up to 10 MB) to draw it, in Icons and Gallery views. Off: pictures show their type's icon.",
                Switch(settings.ServerThumbnails, on => { settings.ServerThumbnails = on; SaveSettings(); }))));

        void FillList()
        {
            listHost.Children.Clear();
            var rows = new List<UIElement>();
            foreach (var server in settings.Servers.ToList())
            {
                var edit = PrefButton("Edit…");
                edit.Click += async (_, _) =>
                {
                    if (await ServerEditor.EditAsync(PrefsRoot, server) is not { } changed) return;
                    await RemoteGate.DisconnectAsync(Binder.Core.Settings.BinderSettings.RootOf(server));
                    settings.Servers = [.. settings.Servers.Select(s => s == server ? changed : s)];
                    SaveSettings();
                    App.Current.ServersChanged();
                    FillList();
                };
                var remove = PrefButton("Remove");
                remove.Click += async (_, _) =>
                {
                    await RemoveServerAsync(server);
                    FillList();
                };
                AutomationProperties.SetName(edit, $"Edit {server.Name}");
                AutomationProperties.SetName(remove, $"Remove {server.Name}");
                string where = $"{server.User ?? Environment.UserName}@{server.Host}" + (server.Port == 22 ? "" : $":{server.Port}") + (server.StartPath ?? "");
                rows.Add(Row(server.Name, where, new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { edit, remove } }));
            }
            if (rows.Count == 0) rows.Add(Row("No servers yet", "Add one to see it in the sidebar. You can also type sftp://user@host/path in the address bar.", null));
            listHost.Children.Add(Group("Saved servers", [.. rows]));
            var add = PrefButton("Add Server…");
            add.Click += async (_, _) =>
            {
                if (await ServerEditor.EditAsync(PrefsRoot, null) is not { } added) return;
                settings.Servers = [.. settings.Servers, added];
                SaveSettings();
                App.Current.ServersChanged();
                FillList();
            };
            listHost.Children.Add(add);
            var configHosts = RemoteGate.AllServers().Where(s => !settings.Servers.Contains(s)).ToList();
            if (configHosts.Count > 0)
                listHost.Children.Add(Group("From ~/.ssh/config", [.. configHosts.Select(h =>
                {
                    var c = Binder.Core.Remote.SshConfig.Load(Binder.Core.Remote.SshConfig.DefaultFile).Resolve(h.Host);
                    string where = $"{c?.User ?? Environment.UserName}@{c?.HostName ?? h.Host}" + (c?.Port is { } p && p != 22 ? $":{p}" : "");
                    return (UIElement)Row(h.Name, where + " · edit it in ~/.ssh/config", null);
                })]));
            listHost.Children.Add(Note("Binder checks each server against your known_hosts (the same file ssh uses) and signs in with keys from your ssh-agent and ~/.ssh (hosts in ~/.ssh/config appear here too). Passwords and passphrases are asked every time and never saved. Links on servers are left alone: Binder never deletes, renames or replaces them."));
        }
        FillList();
        page.Children.Add(listHost);
        return page;
    }

    private UIElement MenubarPane()
    {
        var page = Pane("menubar", "Hisashi is a macOS-style menubar for Windows. When it's running, Binder can put its menus there.");
        page.Children.Add(Group("Hisashi",
            Row("Show Binder's menus in Hisashi's menubar", "File, Edit, View, Go and Window menus for the active Binder window.",
                Switch(settings.HisashiMenubar, on => { App.Current.SetMenubarEnabled(on); SaveSettings(); }))));
        return page;
    }

    private UIElement KeyboardPane()
    {
        var page = Pane("keyboard", "Keyboard shortcuts. They follow Windows' conventions.");
        UIElement K(string what, string keys) => Row(what, null, new Border
        {
            Background = Res("PillBackground"), BorderBrush = Res("PillBorder"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6),
            Padding = new Thickness(8, 3, 8, 3), Child = new TextBlock { Text = keys, FontSize = 12, Foreground = Res("PrimaryText") },
        });
        page.Children.Add(Group("Moving around",
            K("Back / Forward", "Alt+Left / Alt+Right"), K("Enclosing folder", "Alt+Up"), K("Open selection", "Enter"),
            K("Search", "Ctrl+F"), K("Refresh", "F5"), K("Quick Look", "Space")));
        page.Children.Add(Group("Views and windows",
            K("List / Icons / Columns / Gallery", "Ctrl+1 … Ctrl+4"), K("New tab", "Ctrl+T"), K("Close tab", "Ctrl+W"),
            K("Next / previous tab", "Ctrl+Tab / Ctrl+Shift+Tab"), K("Preview pane", "Ctrl+Shift+P"), K("Hidden files", "Ctrl+Shift+."), K("Settings", "Ctrl+,")));
        page.Children.Add(Group("Files",
            K("Copy / Cut / Paste", "Ctrl+C / Ctrl+X / Ctrl+V"), K("Duplicate", "Ctrl+D"), K("Rename", "F2"),
            K("Move to Recycle Bin", "Delete"), K("Delete permanently", "Shift+Delete"), K("New folder", "Ctrl+Shift+N"),
            K("New folder with selection", "Ctrl+Alt+N"), K("Get Info", "Ctrl+I"), K("Invert selection", "Ctrl+Shift+I"),
            K("Undo / Redo", "Ctrl+Z / Ctrl+Y")));
        return page;
    }

    private UIElement ExplorerPane()
    {
        var page = Pane("explorer", "Use Binder instead of File Explorer for folders, drives and Win+E.");
        var manager = new DefaultFileManager();
        ToggleSwitch? takeover = null;
        takeover = Switch(manager.IsEnabled, on =>
        {
            try
            {
                if (on) manager.Enable(Environment.ProcessPath!);
                else manager.Restore();
                App.Current.SetBackgroundMode(on);
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
            {
                ShowBanner("Couldn't change the default file manager: " + ex.Message);
            }
        });
        var restore = PrefButton("Restore File Explorer");
        restore.Click += (_, _) =>
        {
            manager.Restore();
            App.Current.SetBackgroundMode(false);
            if (takeover is not null) takeover.IsOn = false;
            ShowBanner("File Explorer is the default again.");
        };
        page.Children.Add(Group("Default file manager",
            Row("Open folders with Binder", "Folders, drives and Win+E open in Binder, and Binder starts quietly at sign-in with a tray icon.", takeover),
            Row("Put File Explorer back", "Undoes everything exactly as it was. Uninstalling Binder does this too.", restore)));
        page.Children.Add(Note("Only your own user's settings change (nothing machine-wide, no administrator rights). Binder records what it replaced and restores it."));
        return page;
    }

    private UIElement AboutPane()
    {
        var page = new StackPanel { Padding = new Thickness(30, 26, 30, 30), Spacing = 20 };
        var head = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 20 };
        head.Children.Add(AppIcon(96));
        var title = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Spacing = 4 };
        title.Children.Add(new TextBlock { Text = "Binder", FontSize = 30, FontFamily = Font("UiFontBold"), Foreground = Res("PrimaryText") });
        title.Children.Add(new TextBlock { Text = $"Version {AppVersion.Number}" + (AppVersion.Commit is { } c ? $" (build {c})" : ""), Foreground = Res("SecondaryText"), IsTextSelectionEnabled = true });
        title.Children.Add(new TextBlock { Text = "A native Windows file manager with a calm, Finder-style window.", Foreground = Res("SecondaryText"), TextWrapping = TextWrapping.Wrap });
        head.Children.Add(title);
        page.Children.Add(head);

        UIElement Fact(string what, string value) => Row(what, null, new TextBlock { Text = value, Foreground = Res("SecondaryText"), TextAlignment = TextAlignment.Right, TextWrapping = TextWrapping.Wrap, MaxWidth = 380, IsTextSelectionEnabled = true });
        page.Children.Add(Group("Built with",
            Fact("Language and runtime", $"C# on .NET {Environment.Version.Major} (self-contained)"),
            Fact("User interface", "WinUI 3 · Windows App SDK 1.8"),
            Fact("File operations", "Windows Shell IFileOperation: the same copy, move and recycle as Explorer"),
            Fact("Icons, thumbnails, menus", "Windows Shell (IShellItemImageFactory, IContextMenu)"),
            Fact("Archives", "System.IO.Compression for ZIP and tar.gz; Windows' bsdtar for 7z and RAR"),
            Fact("Typeface", "Inter (SIL Open Font License)"),
            Fact("Installer", "Forge")));
        page.Children.Add(Group("This computer",
            Fact("Windows", Environment.OSVersion.Version.ToString()),
            Fact("Architecture", RuntimeInformation.ProcessArchitecture.ToString().ToLowerInvariant()),
            Fact("Settings folder", ShortPath(Path.GetDirectoryName(BinderSettings.DefaultFile) ?? ""))));

        var links = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        foreach (var (text, url) in new[] { ("Project page", ProjectUrl), ("Report an issue", ProjectUrl + "/issues"), ("Release notes", ProjectUrl + "/releases") })
        {
            var b = PrefButton(text);
            b.Click += (_, _) => Process.Start(new ProcessStartInfo(url) { UseShellExecute = true })?.Dispose();
            links.Children.Add(b);
        }
        page.Children.Add(links);
        page.Children.Add(Note("MIT License · Copyright (c) 2026 fezcode"));
        return page;
    }

    /// <summary>A path with the user's own folders written as %APPDATA% / %LOCALAPPDATA% / %USERPROFILE% (shorter, and no user name on screen).</summary>
    private static string ShortPath(string path)
    {
        foreach (var (folder, name) in new[] { (Environment.SpecialFolder.ApplicationData, "%APPDATA%"), (Environment.SpecialFolder.LocalApplicationData, "%LOCALAPPDATA%"), (Environment.SpecialFolder.UserProfile, "%USERPROFILE%") })
        {
            string root = Environment.GetFolderPath(folder);
            if (root.Length > 0 && path.StartsWith(root, StringComparison.OrdinalIgnoreCase)) return name + path[root.Length..];
        }
        return path;
    }

    /// <summary>A 0–100 % slider for a 0–1 setting; applies live, saves when the drag ends.</summary>
    private Slider TransparencySlider(double value, Action<double> set)
    {
        var slider = new Slider { Minimum = 0, Maximum = 100, StepFrequency = 1, Value = Math.Round(value * 100), Width = 220 };
        var save = DispatcherQueue.CreateTimer();
        save.Interval = TimeSpan.FromMilliseconds(400);
        save.IsRepeating = false;
        save.Tick += (_, _) => SaveSettings();
        slider.ValueChanged += (_, e) =>
        {
            set(e.NewValue / 100);
            App.Current.ApplyTheme();
            save.Stop(); save.Start();
        };
        return slider;
    }

    private static Windows.UI.Color ParseHex(string hex)
    {
        uint rgb = uint.Parse(hex[1..], System.Globalization.NumberStyles.HexNumber);
        return Windows.UI.Color.FromArgb(255, (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
    }
}

/// <summary>Binder's version from the assembly: "0.1.0", and the build's commit when it was built from git.</summary>
internal static class AppVersion
{
    private static readonly string Full =
        typeof(AppVersion).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "0.0.0";

    public static string Number => Full.Split('+')[0];
    public static string? Commit => Full.Split('+') is [_, var c, ..] && c.Length >= 7 ? c[..7] : null;
}
