using Binder.Core.Sidebar;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace Binder;

/// <summary>Edit Sidebar…: tick what the sidebar shows (built-in entries, tags) and keep or drop favorites and pins.</summary>
public sealed partial class MainWindow
{
    private bool sidebarEditOpen;

    internal async Task EditSidebarAsync()
    {
        if (sidebarEditOpen) return;
        sidebarEditOpen = true;
        try
        {
            var hideable = await Task.Run(() => SidebarModel.Hideable(DriveInfo.GetDrives()));
            var hidden = new HashSet<string>(settings.HiddenSidebarItems, StringComparer.OrdinalIgnoreCase);
            var favorites = CurrentFavorites();
            var pinned = settings.Pinned.ToList();

            var builtIn = new List<(CheckBox Box, string Path)>();
            var keptFavorites = new List<(CheckBox Box, string Path)>();
            var keptPins = new List<(CheckBox Box, string Path)>();
            var panel = new StackPanel { Spacing = 2, MinWidth = 360 };

            void Section(string title)
            {
                panel.Children.Add(new TextBlock
                {
                    Text = title, FontSize = 12, Margin = new Thickness(0, panel.Children.Count == 0 ? 0 : 14, 0, 4),
                    FontFamily = (FontFamily)Application.Current.Resources["UiFontSemiBold"],
                    Foreground = (Brush)Application.Current.Resources["SecondaryText"],
                });
            }
            CheckBox Box(string title, bool on, string? tooltip = null)
            {
                var box = new CheckBox { Content = title, IsChecked = on, MinHeight = 30 };
                if (tooltip is not null) ToolTipService.SetToolTip(box, tooltip);
                panel.Children.Add(box);
                return box;
            }

            if (pinned.Count > 0)
            {
                Section("Pinned");
                foreach (var p in pinned) keptPins.Add((Box(SidebarModel.FavoriteTitle(p), true, p), p));
            }
            Section("Favorites");
            foreach (var f in favorites) keptFavorites.Add((Box(SidebarModel.FavoriteTitle(f), true, f), f));
            foreach (var section in hideable)
            {
                Section(section.Title.Length > 0 ? section.Title : "Recents and Shared");
                foreach (var item in section.Items) builtIn.Add((Box(item.Title, !hidden.Contains(item.Path)), item.Path));
            }

            var reset = new HyperlinkButton { Content = "Restore defaults", Margin = new Thickness(0, 12, 0, 0) };
            panel.Children.Add(reset);
            reset.Click += (_, _) =>
            {
                foreach (var (box, _) in builtIn) box.IsChecked = true;
            };

            var dialog = new ContentDialog
            {
                XamlRoot = Root.XamlRoot,
                Title = "Edit Sidebar",
                Content = new ScrollViewer { Content = panel, MaxHeight = 520 },
                PrimaryButtonText = "Save",
                CloseButtonText = "Cancel",
                DefaultButton = ContentDialogButton.Primary,
                RequestedTheme = Root.ActualTheme,
            };
            if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;

            settings.HiddenSidebarItems = builtIn.Where(b => b.Box.IsChecked != true).Select(b => b.Path).ToList();
            settings.Pinned = keptPins.Where(b => b.Box.IsChecked == true).Select(b => b.Path).ToList();
            var keptFavs = keptFavorites.Where(b => b.Box.IsChecked == true).Select(b => b.Path).ToList();
            if (keptFavs.Count != favorites.Count) settings.Favorites = keptFavs;
            SaveSettings();
            RebuildSidebar();
        }
        finally { sidebarEditOpen = false; }
    }
}
