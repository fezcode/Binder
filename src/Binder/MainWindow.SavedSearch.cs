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
        var name = new TextBox { Header = "Name", Text = search.Query, };
        var dialog = Binder.Operations.Dialogs.Create(Root.XamlRoot, "Save Search",
            $"Searches “{search.Query}” in {Location.Title(search.Folder)} each time you open it.", name,
            glyph: "\uE721", accept: "Save", focus: name);
        if (!await dialog.ShowAsync()) return;
        string title = string.IsNullOrWhiteSpace(name.Text) ? search.Query : name.Text.Trim();
        settings.SavedSearches = [.. settings.SavedSearches, new SavedSearch(title, location)];
        SaveSettings();
        RebuildSidebar();
    }
}
