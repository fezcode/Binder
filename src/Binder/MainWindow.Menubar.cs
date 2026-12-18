using Binder.Core.Model;
using Binder.Core.Operations;
using Binder.Core.Places;
using Binder.Core.Polish;
using Binder.Core.Settings;
using Binder.Core.Shell;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Binder;

/// <summary>
/// Binder's menus for Hisashi's macOS-style menubar (hoswl): File, Edit, View, Go, Window and Help, with ticks and
/// greyed items that follow this window's state. A click runs the same command as the matching shortcut.
/// </summary>
public sealed partial class MainWindow
{
    /// <summary>Tells the app this window's menus may have changed (it only sends them for the active window).</summary>
    /// <summary>Changes come in bursts (selection, refreshes): the menus are rebuilt and sent at most every 150 ms.</summary>
    private void MenubarChanged()
    {
        if (!menubarReady) return;
        if (menubarTimer is null)
        {
            menubarTimer = DispatcherQueue.CreateTimer();
            menubarTimer.Interval = TimeSpan.FromMilliseconds(150);
            menubarTimer.IsRepeating = false;
            menubarTimer.Tick += (_, _) => App.Current.RefreshMenubar(this);
        }
        if (!menubarTimer.IsRunning) menubarTimer.Start();
    }

    private Microsoft.UI.Dispatching.DispatcherQueueTimer? menubarTimer;

    /// <summary>Set once the window is fully built (menus read state that setup creates).</summary>
    private bool menubarReady;

    internal IReadOnlyList<HoswlMenu> BuildMenubar()
    {
        var selected = rows.Where(r => r.IsSelected && !r.IsNote).ToList();
        bool any = selected.Count > 0, one = selected.Count == 1;
        bool inFolder = CurrentKind == LocationKind.Folder;
        bool modifiable = CurrentKind is LocationKind.Folder or LocationKind.Search or LocationKind.Recents or LocationKind.Tag;
        bool remote = CurrentKind == LocationKind.Remote; // a server folder: new folder, rename one, delete, cut, paste, duplicate
        bool list = currentView == ViewMode.List;
        HoswlItem Item(string id, string label, string? key = null, bool enabled = true, bool? check = null) => new(id, label, key, enabled, check);
        var sep = HoswlItem.Separator;

        return
        [
            new("file", "File",
            [
                Item("file.newwindow", "New Window", "Ctrl+N"),
                Item("file.newtab", "New Tab", "Ctrl+T"),
                Item("file.newfolder", "New Folder", "Ctrl+Shift+N", inFolder || remote),
                Item("file.newfolderwithselection", selected.Count > 1 ? $"New Folder with Selection ({selected.Count} Items)" : "New Folder with Selection", "Ctrl+Alt+N", inFolder && selected.Count > 1),
                sep,
                Item("file.open", "Open", "Enter", any),
                Item("file.getinfo", "Get Info", "Ctrl+I", one && !remote),
                Item("file.rename", selected.Count > 1 ? $"Rename {selected.Count} Items…" : "Rename", "F2", (modifiable && any) || (remote && one)),
                Item("file.compress", "Compress to ZIP", null, modifiable && any),
                Item("file.trash", remote ? "Delete…" : "Move to Recycle Bin", "Delete", (modifiable || remote) && any),
                sep,
                Item("file.closetab", "Close Tab", "Ctrl+W", tabs.Count > 1),
                Item("file.closewindow", "Close Window"),
            ]),
            new("edit", "Edit",
            [
                Item("edit.undo", operations.UndoLabel ?? "Undo", "Ctrl+Z", operations.CanUndo),
                Item("edit.redo", operations.RedoLabel ?? "Redo", "Ctrl+Y", operations.CanRedo),
                sep,
                Item("edit.cut", "Cut", "Ctrl+X", (modifiable || remote) && any),
                Item("edit.copy", "Copy", "Ctrl+C", any && CurrentKind is not (LocationKind.Recycle or LocationKind.Zip)),
                Item("edit.paste", "Paste", "Ctrl+V", (inFolder || remote) && FileClipboard.HasFiles()),
                Item("edit.duplicate", "Duplicate", "Ctrl+D", (modifiable || remote) && any),
                sep,
                Item("edit.selectall", "Select All", "Ctrl+A"),
                Item("edit.invert", "Invert Selection", "Ctrl+Shift+I"),
                Item("edit.pattern", "Select by Pattern…"),
                sep,
                Item("edit.find", "Find", "Ctrl+F"),
                Item("edit.settings", "Settings…", "Ctrl+,"),
            ]),
            new("view", "View",
            [
                Item("view.list", "as List", "Ctrl+1", check: currentView == ViewMode.List),
                Item("view.icons", "as Icons", "Ctrl+2", check: currentView == ViewMode.Icons),
                Item("view.columns", "as Columns", "Ctrl+3", check: currentView == ViewMode.Columns),
                Item("view.gallery", "as Gallery", "Ctrl+4", check: currentView == ViewMode.Gallery),
                sep,
                new("view.sort", "Sort By", Items:
                [
                    Item("sort.name", "Name", check: currentSort.Column == SortColumn.Name),
                    Item("sort.modified", "Date Modified", check: currentSort.Column == SortColumn.Modified),
                    Item("sort.created", "Date Created", check: currentSort.Column == SortColumn.Created),
                    Item("sort.size", "Size", check: currentSort.Column == SortColumn.Size),
                    Item("sort.kind", "Kind", check: currentSort.Column == SortColumn.Kind),
                    Item("sort.accessed", "Date Accessed", check: currentSort.Column == SortColumn.Accessed),
                    Item("sort.extension", "Extension", check: currentSort.Column == SortColumn.Extension),
                    sep,
                    Item("sort.descending", "Descending", check: !currentSort.Ascending),
                    Item("sort.foldersfirst", "Keep Folders on Top", check: currentSort.FoldersFirst),
                ]),
                new("view.group", "Group By", Enabled: list, Items:
                [
                    Item("group.none", "None", enabled: list, check: currentGroup == GroupBy.None),
                    Item("group.kind", "Kind", enabled: list, check: currentGroup == GroupBy.Kind),
                    Item("group.date", "Date Modified", enabled: list, check: currentGroup == GroupBy.DateModified),
                    Item("group.size", "Size", enabled: list, check: currentGroup == GroupBy.Size),
                ]),
                Item("view.sizes", "Calculate All Sizes", check: settings.CalculateFolderSizes),
                sep,
                Item("view.preview", "Show Preview", "Ctrl+Shift+P", check: settings.ShowPreviewPane),
                Item("view.hidden", "Show Hidden Files", "Ctrl+Shift+.", check: settings.ShowHidden),
                Item("view.extensions", "Show File Extensions", check: settings.ShowExtensions),
            ]),
            new("go", "Go",
            [
                Item("go.back", "Back", "Alt+Left", history.CanGoBack),
                Item("go.forward", "Forward", "Alt+Right", history.CanGoForward),
                Item("go.up", "Enclosing Folder", "Alt+Up", tree.Folder is { } f && Location.KindOf(f) == LocationKind.Folder && Path.GetDirectoryName(f.TrimEnd('\\')) is not null),
                sep,
                Item("go.recents", "Recents"),
                Item("go.desktop", "Desktop"),
                Item("go.documents", "Documents"),
                Item("go.downloads", "Downloads"),
                Item("go.home", "Home"),
                Item("go.thispc", "This PC"),
                Item("go.network", "Network"),
                Item("go.recycle", "Recycle Bin"),
                sep,
                Item("go.folder", "Go to Folder…", "Ctrl+L"),
            ]),
            new("window", "Window",
            [
                Item("window.minimize", "Minimize"),
                Item("window.zoom", "Zoom"),
                sep,
                Item("window.nexttab", "Show Next Tab", "Ctrl+Tab", tabs.Count > 1),
                Item("window.previoustab", "Show Previous Tab", "Ctrl+Shift+Tab", tabs.Count > 1),
            ]),
            new("help", "Help",
            [
                Item("help.about", "About Binder"),
            ]),
        ];
    }

    /// <summary>Runs a menubar click (on the UI thread, for the active window).</summary>
    internal void RunMenubarCommand(string id)
    {
        if (Binder.Operations.Dialogs.IsOpen(Root.XamlRoot)) return; // a modal is waiting for an answer
        switch (id)
        {
            case "file.newwindow": App.Current.OpenWindow(tree.Folder); break;
            case "file.newtab": OpenTab(tree.Folder ?? KnownFolders.Home); break;
            case "file.newfolder": Fire(() => NewItemAsync(folderItem: true)); break;
            case "file.newfolderwithselection": Fire(() => NewFolderWithSelectionAsync()); break;
            case "file.open": OpenSelection(); break;
            case "file.getinfo": GetInfoSelection(); break;
            case "file.rename": BeginRenameSelection(); break;
            case "file.compress": Fire(() => CompressSelectionAsync()); break;
            case "file.trash": Fire(() => DeleteSelectionAsync(permanent: false)); break;
            case "file.closetab": if (tabs.Count > 1) CloseTab(activeTab); break;
            case "file.closewindow": Close(); break;

            case "edit.undo": Fire(() => operations.UndoAsync()); break;
            case "edit.redo": Fire(() => operations.RedoAsync()); break;
            case "edit.cut": CopySelection(cut: true); break;
            case "edit.copy": CopySelection(cut: false); break;
            case "edit.paste": Fire(() => PasteAsync(intoSelectedFolder: false)); break;
            case "edit.duplicate": Fire(() => DuplicateAsync()); break;
            case "edit.selectall": SelectAllRows(); break;
            case "edit.invert": InvertSelection(); break;
            case "edit.pattern": _ = SelectByPatternAsync(); break;
            case "edit.find": OpenSearch(); break;
            case "edit.settings": _ = ShowSettingsAsync(); break;

            case "view.list": ApplyView(ViewMode.List, save: true); break;
            case "view.icons": ApplyView(ViewMode.Icons, save: true); break;
            case "view.columns": ApplyView(ViewMode.Columns, save: true); break;
            case "view.gallery": ApplyView(ViewMode.Gallery, save: true); break;
            case "sort.name": ApplySort(currentSort with { Column = SortColumn.Name }); break;
            case "sort.modified": ApplySort(currentSort with { Column = SortColumn.Modified }); break;
            case "sort.created": ApplySort(currentSort with { Column = SortColumn.Created }); break;
            case "sort.size": ApplySort(currentSort with { Column = SortColumn.Size }); break;
            case "sort.kind": ApplySort(currentSort with { Column = SortColumn.Kind }); break;
            case "sort.accessed": ApplySort(currentSort with { Column = SortColumn.Accessed }); break;
            case "sort.extension": ApplySort(currentSort with { Column = SortColumn.Extension }); break;
            case "sort.descending": ApplySort(currentSort with { Ascending = !currentSort.Ascending }); break;
            case "sort.foldersfirst": ApplySort(currentSort with { FoldersFirst = !currentSort.FoldersFirst }); break;
            case "group.none": SetGroup(GroupBy.None); break;
            case "group.kind": SetGroup(GroupBy.Kind); break;
            case "group.date": SetGroup(GroupBy.DateModified); break;
            case "group.size": SetGroup(GroupBy.Size); break;
            case "view.sizes": SetCalculateSizes(!settings.CalculateFolderSizes); break;
            case "view.preview": SetPreviewPane(!settings.ShowPreviewPane); break;
            case "view.hidden": SetShowHidden(!settings.ShowHidden); break;
            case "view.extensions": SetShowExtensions(!settings.ShowExtensions); break;

            case "go.back": GoBack(); break;
            case "go.forward": GoForward(); break;
            case "go.up": GoUp(); break;
            case "go.recents": NavigateTo(Location.Recents); break;
            case "go.desktop": NavigateTo(KnownFolders.Desktop); break;
            case "go.documents": NavigateTo(KnownFolders.Documents); break;
            case "go.downloads": NavigateTo(KnownFolders.Downloads); break;
            case "go.home": NavigateTo(KnownFolders.Home); break;
            case "go.thispc": NavigateTo(Location.ThisPc); break;
            case "go.network": NavigateTo(Location.Network); break;
            case "go.recycle": NavigateTo(Location.RecycleBin); break;
            case "go.folder": BeginGoTo(); break;

            case "window.minimize": Frame.Minimize(); break;
            case "window.zoom": ToggleMaximized(); break;
            case "window.nexttab": CycleTab(1); break;
            case "window.previoustab": CycleTab(-1); break;

            case "help.about": _ = ShowAboutAsync(); break;
        }
        MenubarChanged();
    }

    private void SelectAllRows()
    {
        var list = ActiveList;
        if (list.SelectionMode == ListViewSelectionMode.Extended) list.SelectAll();
    }

    private async Task ShowAboutAsync()
    {
        string version = typeof(MainWindow).Assembly.GetName().Version?.ToString(3) ?? "";
        await Binder.Operations.Dialogs.Create(Root.XamlRoot, "Binder", $"Version {version}\nA native Windows file manager with a Finder-style window.",
            glyph: "\uE8B7", accept: null, cancel: "OK").ShowAsync();
    }
}
