using Binder.Core.Shell;
using Binder.Core.Sidebar;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Binder;

/// <summary>Eject buttons on removable drives in the sidebar (and Eject in their menu).</summary>
public sealed partial class MainWindow
{
    /// <summary>Puts a small eject button at the right end of a drive's sidebar entry.</summary>
    private void AddEjectButton(Button entry, SidebarItem item)
    {
        if (entry.Content is not UIElement label) return;
        var eject = new Button
        {
            Style = (Style)Application.Current.Resources["GhostButton"],
            Content = new FontIcon { Glyph = "\uF847", FontSize = 13, FontFamily = (Microsoft.UI.Xaml.Media.FontFamily)Application.Current.Resources["IconFont"] },
            Width = 26, Height = 24, Padding = new Thickness(0), CornerRadius = new CornerRadius(6),
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center,
        };
        ToolTipService.SetToolTip(eject, "Eject " + item.Title);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(eject, "Eject " + item.Title);
        eject.Click += (_, _) => _ = EjectAsync(item.Path, item.Title);
        entry.Content = null;
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.Children.Add(label);
        Grid.SetColumn(eject, 1);
        grid.Children.Add(eject);
        entry.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        entry.Content = grid;
    }

    /// <summary>Ejects a drive (sidebar button and menu, This PC cards); the sidebar and This PC update once it's gone.</summary>
    private async Task EjectAsync(string root, string title)
    {
        // Leave the drive first: Binder watching or showing it could keep it busy.
        if (tree.Folder is { } shown && shown.StartsWith(root.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
            NavigateTo(KnownFolders.Home);
        ShowBanner($"Ejecting {title}…");
        if (await DriveEject.EjectAsync(root, TimeSpan.FromSeconds(8)))
        {
            ShowBanner($"{title} can be safely removed.");
            RebuildSidebar();
            if (drivesShown) BuildDrivesPage();
        }
        else ShowBanner($"{title} couldn't be ejected. Close any files open on it and try again.");
    }
}
