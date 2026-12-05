using Binder.Core.Places;
using Binder.Core.Sidebar;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Binder;

/// <summary>Save Search… (⋯ menu, or the empty space in search results): keeps the search in the sidebar.</summary>
public sealed partial class MainWindow
{
    private void SaveSearchClick(object sender, RoutedEventArgs e) => _ = SaveSearchAsync();

    private async Task SaveSearchAsync()
    {
        if (tree.Folder is not { } location || Location.ParseSearch(location) is not { } search)
        {
            ShowBanner("Search first (Ctrl+F), then save the search.");
            return;
        }
        if (settings.SavedSearches.Any(s => s.Location == location)) { ShowBanner("This search is already in the sidebar."); return; }
        var name = new TextBox { Header = "Name", Text = search.Query, MinWidth = 320 };
        var dialog = new ContentDialog
        {
            XamlRoot = Root.XamlRoot,
            Title = "Save Search",
            Content = new StackPanel
            {
                Spacing = 8,
                Children = { name, PaneDetail($"Searches “{search.Query}” in {Location.Title(search.Folder)} each time you open it.") },
            },
            PrimaryButtonText = "Save",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Primary,
            RequestedTheme = Root.ActualTheme,
        };
        name.Loaded += (_, _) => { name.Focus(FocusState.Programmatic); name.SelectAll(); };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
        string title = string.IsNullOrWhiteSpace(name.Text) ? search.Query : name.Text.Trim();
        settings.SavedSearches = [.. settings.SavedSearches, new SavedSearch(title, location)];
        SaveSettings();
        RebuildSidebar();
    }
}
