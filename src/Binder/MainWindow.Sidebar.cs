using Binder.Core.Places;
using Binder.Core.Sidebar;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;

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

    private void FavoriteMenu(Button button, SidebarItem item, RightTappedRoutedEventArgs e)
    {
        var favs = CurrentFavorites();
        int index = favs.FindIndex(f => string.Equals(f.TrimEnd('\\'), item.Path.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase));
        if (index < 0) return;
        e.Handled = true;
        var menu = NewMenu();
        Add(menu, "Remove from Favorites", "", () => { favs.RemoveAt(index); SetFavorites(favs); });
        if (index > 0) Add(menu, "Move Up", "", () => { (favs[index - 1], favs[index]) = (favs[index], favs[index - 1]); SetFavorites(favs); });
        if (index < favs.Count - 1) Add(menu, "Move Down", "", () => { (favs[index + 1], favs[index]) = (favs[index], favs[index + 1]); SetFavorites(favs); });
        menu.ShowAt(button, new Microsoft.UI.Xaml.Controls.Primitives.FlyoutShowOptions { Position = e.GetPosition(button) });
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
    }

    private bool sidebarRefreshing;
    /// <summary>"Local Disk (C:)" style titles by drive root, refreshed with the sidebar (never queried on the UI thread).</summary>
    private readonly Dictionary<string, string> driveTitles = new(StringComparer.OrdinalIgnoreCase);

    private string DriveTitleFor(string root) =>
        driveTitles.TryGetValue(root, out var title) ? title : SidebarModel.DriveTitle(root, null);

    private async Task RefreshSidebarAsync()
    {
        if (sidebarRefreshing) return;
        sidebarRefreshing = true;
        var favorites = settings.Favorites?.ToList();
        try
        {
            var (signature, sections) = await Task.Run(() =>
            {
                var drives = DriveInfo.GetDrives();
                string sig = string.Join("|", drives.Select(d => d.Name + (d.IsReady ? "+" : "-")));
                return (sig, SidebarModel.Build(drives, favorites));
            });
            if (signature == drivesSignature) return;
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
                SidebarPanel.Children.Add(new TextBlock
                {
                    Text = section.Title,
                    FontSize = 12,
                    FontFamily = (FontFamily)Application.Current.Resources["UiFontSemiBold"],
                    Foreground = (Brush)Application.Current.Resources["SecondaryText"],
                    Margin = new Thickness(10, SidebarPanel.Children.Count == 0 ? 4 : 18, 0, 6),
                });
            foreach (var item in section.Items)
            {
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
                            new FontIcon { Glyph = Glyph(item.Icon), FontSize = 17, FontFamily = (FontFamily)Application.Current.Resources["IconFont"] },
                            new TextBlock { Text = item.Title, FontSize = 14, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis },
                        },
                    },
                };
                ToolTipService.SetToolTip(button, item.Path);
                button.Click += (_, _) => NavigateTo(item.Path);
                if (Location.IsWritable(item.Path)) AttachDropTarget(button, () => item.Path);
                if (section.Title == "Favorites") button.RightTapped += (_, e) => FavoriteMenu(button, item, e);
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
