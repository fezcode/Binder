using Binder.Core.Places;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Input;
using Windows.System;

namespace Binder;

/// <summary>The toolbar search: names containing the text, anywhere below the folder on screen.</summary>
public sealed partial class MainWindow
{
    private string? searchReturn; // where Esc goes back to

    private void SearchButtonClick(object sender, RoutedEventArgs e) => OpenSearch();

    private void SearchAccelerator(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs e)
    {
        e.Handled = true;
        OpenSearch();
    }

    private void OpenSearch()
    {
        SearchBox.Visibility = Visibility.Visible;
        SearchBox.Focus(FocusState.Keyboard);
        SearchBox.SelectAll();
    }

    private void SearchKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Enter)
        {
            e.Handled = true;
            string query = SearchBox.Text.Trim();
            if (query.Length == 0) return;
            // Search the folder on screen; when already showing results, search the same folder again.
            string? folder = tree.Folder is { } f && Location.ParseSearch(f) is { } previous ? previous.Folder : TargetFolder(preferSelectedFolder: false);
            if (folder is null) { ShowBanner("Open a folder to search in it."); return; }
            if (Location.IsRemote(folder)) { ShowBanner("Search isn't available on servers."); return; }
            if (tree.Folder is { } current && Location.KindOf(current) != LocationKind.Search) searchReturn = current;
            NavigateTo(Location.Search(folder, query));
        }
        else if (e.Key == VirtualKey.Escape)
        {
            e.Handled = true;
            CloseSearch();
        }
    }

    private void CloseSearch()
    {
        SearchBox.Text = "";
        SearchBox.Visibility = Visibility.Collapsed;
        if (tree.Folder is { } current && Location.KindOf(current) == LocationKind.Search && searchReturn is { } back) NavigateTo(back);
        ActiveList.Focus(FocusState.Programmatic);
    }
}
