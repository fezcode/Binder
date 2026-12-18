using Binder.Core.Places;
using Binder.Core.Model;
using Binder.Core.Sidebar;
using Binder.Imaging;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace Binder;

public sealed partial class MainWindow
{
    private readonly List<TextBlock> crumbLabels = [];
    private readonly List<UIElement> crumbParts = []; // per crumb: [separator before it (i > 0), button]
    private TextBlock? crumbEllipsis;

    private void ConfigurePathBar() => PathBarHost.SizeChanged += (_, _) => FitCrumbs();

    /// <summary>drive › folder › … › selected item, each segment clickable.</summary>
    private string? crumbSignature;

    private void UpdatePathBar()
    {
        if (tree.Folder is not { } folder) return;
        string? target = ActiveList.SelectedItem is RowVm { IsNote: false } vm ? vm.Entry.Path : null;
        var kind = Location.KindOf(folder);
        IReadOnlyList<Crumb> crumbs;
        if (Location.IsVirtual(folder) && kind != LocationKind.Remote && (target is null || kind == LocationKind.Recycle))
        {
            // A virtual place is one segment; a recycled item's real ($Recycle.Bin) path is never shown.
            crumbs = [new Crumb(Location.Title(folder), folder, false)];
            target = null;
        }
        else
        {
            // Inside search results or Recents, a selected item shows where it really lives.
            string parent = target is null || kind == LocationKind.Remote ? folder : Path.GetDirectoryName(target) ?? folder;
            crumbs = Breadcrumb.Build(parent, target, DriveTitleFor);
        }

        // Selection changes call this constantly; most leave the crumbs as they were (moving between folders' rows in
        // search results, or a refresh). Rebuilding a dozen buttons and their icons each time was wasted work.
        bool lastIsFile = target is not null && !(ActiveList.SelectedItem is RowVm { Entry.IsFolder: true });
        string signature = string.Join("\n", crumbs.Select(c => c.Path + "|" + c.Name)) + (lastIsFile ? "|file" : "");
        if (signature == crumbSignature) return;
        crumbSignature = signature;

        Crumbs.Children.Clear();
        crumbLabels.Clear();
        crumbParts.Clear();
        var secondary = (Brush)Application.Current.Resources["SecondaryText"];
        for (int i = 0; i < crumbs.Count; i++)
        {
            var crumb = crumbs[i];
            bool isFile = target is not null && i == crumbs.Count - 1 && !(ActiveList.SelectedItem is RowVm { Entry.IsFolder: true });
            if (i > 0)
            {
                // The arrow between two parts lists the folders inside the part before it (Explorer's address bar).
                var separator = new Button
                {
                    Style = (Style)Application.Current.Resources["GhostButton"],
                    Content = new TextBlock { Text = "›", Foreground = secondary, Margin = new Thickness(0, 0, 0, 1) },
                    Height = 22, Padding = new Thickness(4, 0, 4, 0), Margin = new Thickness(0), CornerRadius = new CornerRadius(5),
                    VerticalAlignment = VerticalAlignment.Center,
                };
                string parentOfNext = crumbs[i - 1].Path;
                if (Location.KindOf(parentOfNext) == LocationKind.Folder)
                {
                    ToolTipService.SetToolTip(separator, "Folders in " + crumbs[i - 1].Name);
                    Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(separator, "Folders in " + crumbs[i - 1].Name);
                    separator.Click += (_, _) => _ = ShowSubfolderMenuAsync(separator, parentOfNext);
                }
                Crumbs.Children.Add(separator);
                crumbParts.Add(separator);
            }
            if (i == 1)
            {
                // Stands in for segments hidden when the path is far too long for the bar.
                crumbEllipsis = new TextBlock { Text = "›  …", Foreground = secondary, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(2, 0, 2, 1), Visibility = Visibility.Collapsed };
                Crumbs.Children.Add(crumbEllipsis);
            }

            var image = new Image { Width = 16, Height = 16 };
            var label = new TextBlock { Text = crumb.Name, FontSize = 13, Foreground = secondary, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
            crumbLabels.Add(label);
            var button = new Button
            {
                Style = (Style)Application.Current.Resources["GhostButton"],
                Height = 26,
                Padding = new Thickness(4, 0, 6, 0),
                CornerRadius = new CornerRadius(6),
                Content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { image, label } },
            };
            ToolTipService.SetToolTip(button, crumb.Path);
            if (!isFile)
            {
                button.Click += (_, _) => NavigateTo(crumb.Path);
                AttachDropTarget(button, () => crumb.Path);
            }
            string path = crumb.Path;
            bool crumbIsFile = isFile;
            button.RightTapped += (_, e) => { e.Handled = true; CrumbMenu(path, crumbIsFile).ShowAt(button, new Microsoft.UI.Xaml.Controls.Primitives.FlyoutShowOptions { Placement = Microsoft.UI.Xaml.Controls.Primitives.FlyoutPlacementMode.TopEdgeAlignedLeft }); /* the bar is at the bottom: open upwards */ };
            Crumbs.Children.Add(button);
            crumbParts.Add(button);

            _ = SetCrumbIcon(image, path, !isFile);
        }
        FitCrumbs();
    }

    /// <summary>
    /// Right-click on a part of the path: open it (here, in a tab or a window), copy its path, open a terminal there,
    /// pin it, its properties, and the full Windows menu. Virtual places (This PC, Recents…) get the open commands.
    /// </summary>
    private MenuFlyout CrumbMenu(string path, bool isFile)
    {
        var menu = NewMenu();
        bool real = Location.KindOf(path) == LocationKind.Folder && !isFile;
        if (isFile)
        {
            Add(menu, "Open", "", () => { if (Binder.Core.Shell.Launcher.Open(path) is { } error) ShowBanner(error); });
            Add(menu, "Show in Folder", "", () => NavigateTo(Path.GetDirectoryName(path)!, select: path));
        }
        else
        {
            Add(menu, "Open", "", () => NavigateTo(path));
            Add(menu, "Open in New Tab", "", () => OpenTab(path));
            Add(menu, "Open in New Window", "", () => App.Current.OpenWindow(path));
        }
        if (Location.IsVirtual(path)) return menu;
        menu.Items.Add(new MenuFlyoutSeparator());
        Add(menu, "Copy Path", "", () => CopyText(path));
        if (real)
        {
            Add(menu, "Open in Terminal", "", () => OpenTerminalAt(path));
            Add(menu, "Pin to Sidebar", "", () => PinFolder(path));
            Add(menu, "Add to Favorites", "", () => AddFavorite(path));
        }
        menu.Items.Add(new MenuFlyoutSeparator());
        Add(menu, "Properties", "", () => ShowProperties(path));
        Add(menu, "More options", "", () => ShowNativeMenu([path]));
        return menu;
    }

    private async Task SetCrumbIcon(Image image, string path, bool isFolder)
    {
        try { image.Source = IconImages.ToImageSource(await icons.GetAsync(path, isFolder, 16)); }
        catch (Exception e) when (e is System.Runtime.InteropServices.COMException or IOException or UnauthorizedAccessException or ArgumentException) { }
    }

    /// <summary>
    /// When the path is wider than the bar, shrink the widest segments (never the last) with an ellipsis; if
    /// that is still not enough, hide segments after the drive behind "…".
    /// </summary>
    private void FitCrumbs()
    {
        if (crumbLabels.Count == 0) return;
        foreach (var l in crumbLabels) l.MaxWidth = double.PositiveInfinity;
        foreach (var p in crumbParts) p.Visibility = Visibility.Visible;
        if (crumbEllipsis is not null) crumbEllipsis.Visibility = Visibility.Collapsed;
        Crumbs.Measure(new Windows.Foundation.Size(double.PositiveInfinity, double.PositiveInfinity));
        double available = PathBarHost.ActualWidth - 32;
        double overflow = Crumbs.DesiredSize.Width - available;
        if (overflow <= 0 || available <= 0) return;
        ShrinkCrumbs(overflow);

        // Hide whole segments, starting right after the drive, until the rest fits (keep at least the last two).
        // crumbParts layout: [button0, sep1, button1, sep2, button2, ...]
        int hidden = 0;
        while (hidden < crumbLabels.Count - 3)
        {
            Crumbs.Measure(new Windows.Foundation.Size(double.PositiveInfinity, double.PositiveInfinity));
            if (Crumbs.DesiredSize.Width <= available) break;
            hidden++;
            crumbParts[2 * hidden - 1].Visibility = Visibility.Collapsed;
            crumbParts[2 * hidden].Visibility = Visibility.Collapsed;
            if (crumbEllipsis is not null) crumbEllipsis.Visibility = Visibility.Visible;
        }
    }

    private void ShrinkCrumbs(double overflow)
    {

        var widths = crumbLabels.Select(l => l.DesiredSize.Width).ToArray();
        const double min = 36;
        while (overflow > 0.5)
        {
            int widest = -1;
            for (int i = 0; i < widths.Length - 1; i++)
                if (widths[i] > min && (widest < 0 || widths[i] > widths[widest])) widest = i;
            if (widest < 0) break;
            double cut = Math.Min(overflow, widths[widest] - min);
            cut = Math.Max(cut, Math.Min(8, widths[widest] - min));
            widths[widest] -= cut;
            overflow -= cut;
        }
        for (int i = 0; i < widths.Length - 1; i++) crumbLabels[i].MaxWidth = widths[i];
    }
}
