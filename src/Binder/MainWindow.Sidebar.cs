using Binder.Core.Sidebar;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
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
        _ => "",
    };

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
        try
        {
            var (signature, sections) = await Task.Run(() =>
            {
                var drives = DriveInfo.GetDrives();
                string sig = string.Join("|", drives.Select(d => d.Name + (d.IsReady ? "+" : "-")));
                return (sig, SidebarModel.Build(drives));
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
                AttachDropTarget(button, () => item.Path);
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
