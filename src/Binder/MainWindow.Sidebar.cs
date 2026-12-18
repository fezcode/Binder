using Binder.Core.Places;
using Binder.Core.Sidebar;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;

namespace Binder;

public sealed partial class MainWindow
{
    private readonly List<(SidebarItem Item, Button Button)> sidebarButtons = [];
    private string drivesSignature = "";
    private DispatcherQueueTimer? driveTimer;

    private static string Glyph(SidebarIcon icon) => icon switch
    {
        SidebarIcon.Applications => "",
        SidebarIcon.Desktop => "",
        SidebarIcon.Documents => "",
        SidebarIcon.Downloads => "",
        SidebarIcon.Cloud => "",
        SidebarIcon.Home => "",
        SidebarIcon.Drive => "",
        SidebarIcon.RemovableDrive => "",
        SidebarIcon.Recents => "\uE81C",
        SidebarIcon.Shared => "\uE716",
        SidebarIcon.ThisPc => "\uE7F8",
        SidebarIcon.Network => "\uE968",
        SidebarIcon.RecycleBin => "\uE74D",
        SidebarIcon.Pinned => "\uE718",
        SidebarIcon.Search => "\uE721",
        SidebarIcon.Server => "\uE774", // globe: a machine elsewhere
        _ => "\uE8B7", // folder
    };

    /// <summary>The favorites as stored (defaults until the user changes them).</summary>
    private List<string> CurrentFavorites() => settings.Favorites ?? [.. SidebarModel.DefaultFavorites];

    private void SetFavorites(List<string> favorites)
    {
        settings.Favorites = favorites;
        SaveSettings();
        drivesSignature = ""; // force the sidebar to rebuild
        _ = RefreshSidebarAsync();
    }

    private void AddFavorite(string folder)
    {
        var favs = CurrentFavorites();
        if (favs.Any(f => string.Equals(f.TrimEnd('\\'), folder.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))) return;
        favs.Add(folder);
        SetFavorites(favs);
    }

    private static int IndexOf(List<string> list, string path) =>
        list.FindIndex(f => string.Equals(f.TrimEnd('\\'), path.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase));

    /// <summary>Right-click on a sidebar entry: reorder or remove favorites and pins, hide built-ins, edit the sidebar.</summary>
    private void SidebarMenu(Button button, SidebarItem item, string section, RightTappedRoutedEventArgs e)
    {
        e.Handled = true;
        var menu = NewMenu();
        Add(menu, "Open in New Tab", "", () => OpenTab(item.Path));
        Add(menu, "Open in New Window", "", () => App.Current.OpenWindow(item.Path));
        menu.Items.Add(new MenuFlyoutSeparator());
        if (section == "Saved Searches")
        {
            var list = settings.SavedSearches.ToList();
            int at = list.FindIndex(s => s.Location == item.Path);
            if (at < 0) return;
            void SaveList() { settings.SavedSearches = list; SaveSettings(); RebuildSidebar(); }
            Add(menu, "Remove Saved Search", "", () => { list.RemoveAt(at); SaveList(); });
            if (at > 0) Add(menu, "Move Up", "", () => { (list[at - 1], list[at]) = (list[at], list[at - 1]); SaveList(); });
            if (at < list.Count - 1) Add(menu, "Move Down", "", () => { (list[at + 1], list[at]) = (list[at], list[at + 1]); SaveList(); });
        }
        else if (section == "Servers")
        {
            if (ServerFor(item) is { } server)
            {
                Add(menu, "Edit…", "\uE70F", () => ShowSettings("servers"));
                Add(menu, "Disconnect", "\uE8CD", () => _ = RemoteGate.DisconnectAsync(Binder.Core.Settings.BinderSettings.RootOf(server)));
                Add(menu, "Remove Server", "", () => _ = RemoveServerAsync(server));
            }
            else if (Binder.Core.Remote.RemoteLocation.Parse(item.Path) is { } fromConfig)
                Add(menu, "Disconnect", "\uE8CD", () => _ = RemoteGate.DisconnectAsync(fromConfig)); // from ~/.ssh/config: edit it there
        }
        else if (section is "Favorites" or "Pinned")
        {
            bool pinned = section == "Pinned";
            var list = pinned ? [.. settings.Pinned] : CurrentFavorites();
            int index = IndexOf(list, item.Path);
            if (index < 0) return;
            void Save() { if (pinned) SetPinned(list); else SetFavorites(list); }
            Add(menu, pinned ? "Unpin" : "Remove from Favorites", "", () => { list.RemoveAt(index); Save(); });
            if (index > 0) Add(menu, "Move Up", "", () => { (list[index - 1], list[index]) = (list[index], list[index - 1]); Save(); });
            if (index < list.Count - 1) Add(menu, "Move Down", "", () => { (list[index + 1], list[index]) = (list[index], list[index + 1]); Save(); });
        }
        else
        {
            if (item.Icon == SidebarIcon.RemovableDrive) Add(menu, "Eject", "\uF847", () => _ = EjectAsync(item.Path, item.Title));
            Add(menu, "Hide from Sidebar", "", () => SetHiddenSidebarItems([.. settings.HiddenSidebarItems, item.Path]));
        }
        menu.Items.Add(new MenuFlyoutSeparator());
        Add(menu, "Edit Sidebar…", "", () => _ = EditSidebarAsync());
        menu.ShowAt(button, new Microsoft.UI.Xaml.Controls.Primitives.FlyoutShowOptions { Position = e.GetPosition(button) });
    }

    private void SetPinned(List<string> pinned)
    {
        settings.Pinned = pinned;
        SaveSettings();
        RebuildSidebar();
    }

    internal void PinFolder(string folder)
    {
        var pins = settings.Pinned.ToList();
        if (IndexOf(pins, folder) >= 0) return;
        pins.Add(folder);
        SetPinned(pins);
    }

    private void SetHiddenSidebarItems(List<string> hidden)
    {
        settings.HiddenSidebarItems = [.. hidden.Distinct(StringComparer.OrdinalIgnoreCase)];
        SaveSettings();
        RebuildSidebar();
    }

    private void RebuildSidebar()
    {
        drivesSignature = ""; // force the sidebar to rebuild
        _ = RefreshSidebarAsync();
    }

    private void ConfigureSidebar()
    {
        SidebarColumn.Width = new GridLength(Math.Clamp(settings.SidebarWidth, 160, 320) + 16);
        double startWidth = 0;
        SidebarSplitter.DragStarted += () => startWidth = SidebarColumn.ActualWidth - 16;
        SidebarSplitter.Dragged += dx => SidebarColumn.Width = new GridLength(Math.Clamp(startWidth + dx, 160, 320) + 16);
        SidebarSplitter.DragCompleted += () =>
        {
            settings.SidebarWidth = SidebarColumn.ActualWidth - 16;
            SaveSettings();
        };

        _ = RefreshSidebarAsync();
        // Drives come and go (USB sticks, card readers); a poll keeps the Locations list honest. Drive queries
        // can block for seconds on an unreachable network drive, so they run off the UI thread.
        driveTimer = DispatcherQueue.CreateTimer();
        driveTimer.Interval = TimeSpan.FromSeconds(3);
        driveTimer.Tick += (_, _) => _ = RefreshSidebarAsync();
        driveTimer.Start();
        // A closed window must stop polling: the timer would keep it alive and touch the closed window.
        Closed += (_, _) => { windowClosed = true; driveTimer.Stop(); };
    }

    private bool sidebarRefreshing, windowClosed;
    /// <summary>"Local Disk (C:)" style titles by drive root, refreshed with the sidebar (never queried on the UI thread).</summary>
    private readonly Dictionary<string, string> driveTitles = new(StringComparer.OrdinalIgnoreCase);

    private string DriveTitleFor(string root) =>
        driveTitles.TryGetValue(root, out var title) ? title : SidebarModel.DriveTitle(root, null);

    private async Task RefreshSidebarAsync()
    {
        if (sidebarRefreshing) return;
        sidebarRefreshing = true;
        var favorites = settings.Favorites?.ToList();
        var pinned = settings.Pinned.ToList();
        var hidden = settings.HiddenSidebarItems.ToList();
        var saved = settings.SavedSearches.ToList();
        var servers = RemoteGate.On ? RemoteGate.AllServers() : null; // null: no Servers section at all (saved + ~/.ssh/config hosts)
        try
        {
            var (signature, sections) = await Task.Run(() =>
            {
                var drives = DriveInfo.GetDrives();
                string sig = string.Join("|", drives.Select(d => d.Name + (d.IsReady ? "+" : "-")))
                    + "|servers:" + (servers is null ? "off" : string.Join(",", servers.Select(SidebarModel.ServerPath)));
                return (sig, SidebarModel.Build(drives, favorites, pinned, hidden, saved, servers));
            });
            if (windowClosed || signature == drivesSignature) return;
            drivesSignature = signature;
            BuildSidebar(sections);
        }
        finally { sidebarRefreshing = false; }
    }

    private void BuildSidebar(IReadOnlyList<SidebarSection> sections)
    {
        SidebarPanel.Children.Clear();
        sidebarButtons.Clear();
        foreach (var item in sections.SelectMany(s => s.Items).Where(i => i.Icon is SidebarIcon.Drive or SidebarIcon.RemovableDrive))
            driveTitles[item.Path] = item.Title;
        if (history.Current is { } current) UpdateChrome(current);
        foreach (var section in sections)
        {
            if (section.Title.Length > 0)
            {
                var header = new TextBlock
                {
                    Text = section.Title,
                    FontSize = 12,
                    FontFamily = (FontFamily)Application.Current.Resources["UiFontSemiBold"],
                    Foreground = (Brush)Application.Current.Resources["SecondaryText"],
                    Margin = new Thickness(10, SidebarPanel.Children.Count == 0 ? 4 : 18, 0, 6),
                };
                header.RightTapped += (_, e) =>
                {
                    e.Handled = true;
                    var menu = NewMenu();
                    Add(menu, "Edit Sidebar…", "", () => _ = EditSidebarAsync());
                    menu.ShowAt(header, new Microsoft.UI.Xaml.Controls.Primitives.FlyoutShowOptions { Position = e.GetPosition(header) });
                };
                SidebarPanel.Children.Add(header);
            }
            foreach (var item in section.Items)
            {
                // Tags show a colour dot instead of a glyph.
                FrameworkElement icon = item.Tag is { } tag
                    ? new Ellipse { Width = 12, Height = 12, Margin = new Thickness(2, 0, 3, 0), Fill = TagBrushCache[tag], VerticalAlignment = VerticalAlignment.Center }
                    : new FontIcon { Glyph = Glyph(item.Icon), FontSize = 17, FontFamily = (FontFamily)Application.Current.Resources["IconFont"] };
                var button = new Button
                {
                    Style = (Style)Application.Current.Resources["GhostButton"],
                    HorizontalAlignment = HorizontalAlignment.Stretch,
                    HorizontalContentAlignment = HorizontalAlignment.Left,
                    Height = (double)Application.Current.Resources["SidebarRowHeight"],
                    CornerRadius = new CornerRadius(8),
                    Padding = new Thickness(10, 0, 10, 0),
                    Content = new StackPanel
                    {
                        Orientation = Orientation.Horizontal,
                        Spacing = 12,
                        Children =
                        {
                            icon,
                            new TextBlock { Text = item.Title, FontSize = 14, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis },
                        },
                    },
                };
                if (item.Tag is null) ToolTipService.SetToolTip(button, item.Path);
                Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(button, item.Tag is null ? item.Title : item.Title + " tag");
                if (item.Icon == SidebarIcon.Server) button.Click += (_, _) => OpenServer(item);
                else button.Click += (_, _) => NavigateTo(item.Path);
                if (Location.IsWritable(item.Path)) AttachDropTarget(button, () => item.Path);
                string sectionTitle = section.Title;
                button.RightTapped += (_, e) => SidebarMenu(button, item, sectionTitle, e);
                if (item.Icon == SidebarIcon.RemovableDrive) AddEjectButton(button, item);
                if (sectionTitle is "Favorites" or "Pinned") MakeReorderable(button, item, sectionTitle);
                sidebarButtons.Add((item, button));
                SidebarPanel.Children.Add(button);
            }
        }
        HighlightSidebar();
    }

    /// <summary>Marks the sidebar entry for the folder being shown (if it has one).</summary>
    private void HighlightSidebar()
    {
        string? current = history.Current;
        var selected = (Brush)Application.Current.Resources["SidebarSelected"];
        var none = (Brush)Application.Current.Resources["ButtonBackground"];
        foreach (var (item, button) in sidebarButtons)
        {
            bool on = current is not null && string.Equals(item.Path.TrimEnd('\\'), current.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);
            button.Background = on ? selected : none;
        }
    }
}
