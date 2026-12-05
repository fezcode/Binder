using Binder.Core.Model;
using Binder.Core.Places;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Binder;

/// <summary>Small view and selection options: folders on top, extensions, invert selection, new folder with selection.</summary>
public sealed partial class MainWindow
{
    private void SyncViewOptionMenus()
    {
        SortFoldersFirst.IsChecked = currentSort.FoldersFirst;
        ShowExtensionsItem.IsChecked = settings.ShowExtensions;
        ShowPreviewItem.IsChecked = settings.ShowPreviewPane;
        CalculateSizesItem.IsChecked = settings.CalculateFolderSizes;
    }

    private void FoldersFirstClick(object sender, RoutedEventArgs e) =>
        ApplySort(currentSort with { FoldersFirst = SortFoldersFirst.IsChecked });

    private void ShowExtensionsClick(object sender, RoutedEventArgs e) => SetShowExtensions(ShowExtensionsItem.IsChecked);

    private void SetShowExtensions(bool show)
    {
        settings.ShowExtensions = show;
        ShowExtensionsItem.IsChecked = show;
        SaveSettings();
        RowVm.ShowExtensions = settings.ShowExtensions;
        SyncRows(forceReset: true); // every name changes
    }

    private void InvertSelectionClick(object sender, RoutedEventArgs e) => InvertSelection();

    /// <summary>Selects what wasn't selected and unselects what was (top-level and expanded rows alike).</summary>
    private void InvertSelection()
    {
        var list = ActiveList;
        var was = new HashSet<RowVm>(list.SelectedItems.OfType<RowVm>());
        list.SelectedItems.Clear();
        foreach (var vm in rows.Where(r => !r.IsNote && !was.Contains(r))) list.SelectedItems.Add(vm);
    }

    /// <summary>Finder's New Folder with Selection (Ctrl+Alt+N, or the item menu): the new folder starts renaming.</summary>
    private async Task NewFolderWithSelectionAsync()
    {
        var paths = SelectedPaths();
        if (paths.Count == 0 || CurrentKind != LocationKind.Folder) { if (paths.Count > 0) ShowBanner("New Folder with Selection works in a folder."); return; }
        // Items expanded in place can come from different folders; the new folder goes beside the first one.
        string parent = Path.GetDirectoryName(paths[0].TrimEnd('\\'))!;
        if (paths.Any(p => !string.Equals(Path.GetDirectoryName(p.TrimEnd('\\')), parent, StringComparison.OrdinalIgnoreCase)))
        {
            ShowBanner("Select items from one folder to put them in a new folder.");
            return;
        }
        if (await operations.NewFolderWithItemsAsync(paths) is { } folder
            && rows.FirstOrDefault(r => !r.IsNote && string.Equals(r.Entry.Path, folder, StringComparison.OrdinalIgnoreCase)) is { } vm)
            BeginRename(vm);
    }
}
