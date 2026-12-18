using Binder.Core.Places;
using System.Runtime.InteropServices;
using Binder.Core.Operations;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using WinRT.Interop;

namespace Binder;

/// <summary>Binder's Finder-style context menus, with the full Windows menu under "More options".</summary>
public sealed partial class MainWindow
{
    private void FileListRightTapped(object sender, RightTappedRoutedEventArgs e)
    {
        e.Handled = true;
        var vm = (e.OriginalSource as FrameworkElement)?.DataContext as RowVm;
        if (vm is { IsNote: false })
        {
            if (!vm.IsSelected)
            {
                ActiveList.SelectedItems.Clear();
                ActiveList.SelectedItem = vm;
            }
            ItemMenu().ShowAt(ActiveList, new FlyoutShowOptions { Position = e.GetPosition(ActiveList) });
        }
        else
        {
            ActiveList.SelectedItems.Clear();
            BackgroundMenu().ShowAt(ActiveList, new FlyoutShowOptions { Position = e.GetPosition(ActiveList) });
        }
    }

    private MenuFlyout ItemMenu()
    {
        var selected = rows.Where(r => r.IsSelected && !r.IsNote).ToList();
        bool single = selected.Count == 1;
        bool canPaste = FileClipboard.HasFiles();
        var menu = NewMenu();
        var paths = selected.Select(r => r.Entry.Path).ToList();

        if (CurrentKind == LocationKind.Recycle)
        {
            Add(menu, "Put Back", "", () => Fire(() => operations.RestoreRecycledAsync(paths)));
            Add(menu, "Delete Permanently", "", () => Fire(() => operations.DeleteRecycledAsync(paths)), "Delete");
            return menu;
        }
        if (CurrentKind == LocationKind.Remote || selected.All(r => Location.IsRemote(r.Entry.Path))) // a server folder, or server search results
        {
            // Only what works on a server: no shell verbs, tags, Quick Actions or properties (they need local files).
            Add(menu, "Open", "", OpenSelection);
            if (single && selected[0].Entry.IsFolder)
            {
                Add(menu, "Open in New Tab", "\uE8A7", () => OpenTab(selected[0].Entry.Path));
                Add(menu, "Open in New Window", "\uE737", () => App.Current.OpenWindow(selected[0].Entry.Path));
            }
            menu.Items.Add(new MenuFlyoutSeparator());
            Add(menu, "Copy", "\uE8C8", () => CopySelection(cut: false), "Ctrl+C");
            Add(menu, "Cut", "\uE8C6", () => CopySelection(cut: true), "Ctrl+X");
            if (canPaste && single && selected[0].Entry.IsFolder) Add(menu, "Paste into Folder", "\uE77F", () => Fire(() => PasteAsync(intoSelectedFolder: true)), "Ctrl+V");
            Add(menu, "Duplicate", "\uF413", () => Fire(() => DuplicateAsync()), "Ctrl+D");
            if (single) Add(menu, "Rename", "\uE8AC", BeginRenameSelection, "F2");
            Add(menu, "Delete…", "\uE74D", () => Fire(() => DeleteSelectionAsync(permanent: true)), "Delete");
            menu.Items.Add(new MenuFlyoutSeparator());
            Add(menu, "Copy Path", "\uE8C8", CopySelectedPaths);
            return menu;
        }
        if (CurrentKind == LocationKind.Zip)
        {
            Add(menu, "Open", "", OpenSelection);
            if (Location.SplitZip(tree.Folder!) is { } z) Add(menu, "Extract All", "", () => Fire(() => operations.ExtractAllAsync(z.ZipFile)));
            return menu;
        }

        Add(menu, "Open", "", OpenSelection);
        if (single && selected[0].Entry.IsFolder)
        {
            Add(menu, "Open in New Tab", "\uE8A7", () => OpenTab(selected[0].Entry.Path));
            Add(menu, "Open in New Window", "\uE737", () => App.Current.OpenWindow(selected[0].Entry.Path));
        }
        if (single && !selected[0].Entry.IsFolder)
        {
            var openWith = new MenuFlyoutSubItem { Text = "Open With", Icon = Glyph("") };
            openWith.Items.Add(Item("Choose another app…", null, OpenWithSelection));
            menu.Items.Add(openWith);
        }
        menu.Items.Add(new MenuFlyoutSeparator());
        Add(menu, "Copy", "", () => CopySelection(cut: false), "Ctrl+C");
        Add(menu, "Cut", "", () => CopySelection(cut: true), "Ctrl+X");
        if (canPaste && single && selected[0].Entry.IsFolder) Add(menu, "Paste into Folder", "", () => Fire(() => PasteAsync(intoSelectedFolder: true)), "Ctrl+V");
        Add(menu, "Duplicate", "", () => Fire(() => DuplicateAsync()), "Ctrl+D");
        if (single) Add(menu, "Rename", "", BeginRenameSelection, "F2");
        else if (selected.Count > 1 && CurrentKind == LocationKind.Folder) Add(menu, $"Rename {selected.Count} Items…", "", () => _ = BatchRenameAsync(paths), "F2");
        Add(menu, "Move to Recycle Bin", "", () => Fire(() => DeleteSelectionAsync(permanent: false)), "Delete");
        menu.Items.Add(new MenuFlyoutSeparator());
        if (selected.Count > 1 && CurrentKind == LocationKind.Folder) Add(menu, $"New Folder with Selection ({selected.Count} Items)", "", () => Fire(() => NewFolderWithSelectionAsync()), "Ctrl+Alt+N");
        var tagsMenu = new MenuFlyoutSubItem { Text = "Tags", Icon = Glyph("\uE8EC") };
        FillTagMenu(tagsMenu.Items);
        menu.Items.Add(tagsMenu);
        if (selected.Any(r => !r.Entry.IsFolder)) Add(menu, "Share…", "\uE72D", ShareSelection);
        menu.Items.Add(CompressMenu());
        if (QuickActionsMenu(paths) is { } quick) menu.Items.Add(quick);
        Add(menu, "Copy Path", "", CopySelectedPaths);
        if (single && selected[0].Entry.IsFolder && Location.IsWritable(selected[0].Entry.Path))
        {
            Add(menu, "Pin to Sidebar", "\uE718", () => PinFolder(selected[0].Entry.Path));
            Add(menu, "Add to Favorites", "\uE734", () => AddFavorite(selected[0].Entry.Path));
        }
        if (single && !selected[0].Entry.IsFolder && Archives.IsArchive(selected[0].Entry.Path) && CurrentKind == LocationKind.Folder)
            Add(menu, $"Extract to “{Path.GetFileName(Archives.ExtractFolderFor(selected[0].Entry.Path))}\\”", "\uE8B7",
                () => Fire(() => operations.ExtractArchiveAsync(selected[0].Entry.Path)));
        if (single) Add(menu, "Get Info", "", () => _ = ShowGetInfoAsync(selected[0]), "Ctrl+I");
        if (single) Add(menu, "Properties", "", () => ShowProperties(selected[0].Entry.Path));
        menu.Items.Add(new MenuFlyoutSeparator());
        Add(menu, "More options", "", () => ShowNativeMenu(selected.Select(r => r.Entry.Path).ToList()));
        return menu;
    }

    private MenuFlyout BackgroundMenu()
    {
        var menu = NewMenu();
        switch (CurrentKind)
        {
            case LocationKind.Recycle:
                Add(menu, "Empty Recycle Bin", "", () => { RecycleBin.Empty(WindowNative.GetWindowHandle(this)); _ = RefreshAsync(); });
                return menu;
            case LocationKind.Zip:
                if (Location.SplitZip(tree.Folder!) is { } z) Add(menu, "Extract All", "", () => Fire(() => operations.ExtractAllAsync(z.ZipFile)));
                return menu;
            case LocationKind.Search:
                Add(menu, "Save Search…", "\uE721", () => _ = SaveSearchAsync());
                Add(menu, "Refresh", "\uE72C", Reload, "F5");
                return menu;
            case LocationKind.Remote:
                Add(menu, "New Folder", "\uE8F4", () => Fire(() => NewItemAsync(folderItem: true)), "Ctrl+Shift+N");
                if (FileClipboard.HasFiles()) Add(menu, "Paste", "\uE77F", () => Fire(() => PasteAsync(intoSelectedFolder: false)), "Ctrl+V");
                Add(menu, "Refresh", "\uE72C", Reload, "F5");
                menu.Items.Add(new MenuFlyoutSeparator());
                if (tree.Folder is { } serverFolder) Add(menu, "Open in New Window", "\uE737", () => App.Current.OpenWindow(serverFolder));
                if (tree.Folder is { } at && Binder.Core.Remote.RemoteLocation.Parse(at) is { } server)
                    Add(menu, "Disconnect", "\uE8CD", () => { _ = RemoteGate.DisconnectAsync(server); ShowBanner($"Disconnected from {server.Host}."); });
                return menu;
            case not LocationKind.Folder:
                Add(menu, "Refresh", "", Reload, "F5");
                return menu;
        }
        Add(menu, "New Folder", "", () => Fire(() => NewItemAsync(folderItem: true)), "Ctrl+Shift+N");
        Add(menu, "New Text Document", "", () => Fire(() => NewItemAsync(folderItem: false)));
        if (FileClipboard.HasFiles()) Add(menu, "Paste", "", () => Fire(() => PasteAsync(intoSelectedFolder: false)), "Ctrl+V");
        if (operations.CanUndo) Add(menu, operations.UndoLabel!, "", () => Fire(() => operations.UndoAsync()), "Ctrl+Z");
        Add(menu, "Refresh", "\uE72C", Reload, "F5");
        menu.Items.Add(new MenuFlyoutSeparator());
        if (tree.Folder is { } here) Add(menu, "Open in New Window", "\uE737", () => App.Current.OpenWindow(here));
        Add(menu, "Copy Path", "", () => CopyText(tree.Folder));
        Add(menu, "Open in Terminal", "", () => OpenTerminalClick(this, new RoutedEventArgs()));
        if (tree.Folder is { } shown) Add(menu, "Pin to Sidebar", "", () => PinFolder(shown));
        if (tree.Folder is { } folder) Add(menu, "Properties", "", () => ShowProperties(folder));
        menu.Items.Add(new MenuFlyoutSeparator());
        Add(menu, "More options", "", ShowNativeBackgroundMenu);
        return menu;
    }

    private void CopySelectedPaths() => CopyText(string.Join(Environment.NewLine, SelectedPaths().Select(p => p.Contains(' ') ? $"\"{p}\"" : p)));

    private static void CopyText(string? text)
    {
        if (string.IsNullOrEmpty(text)) return;
        var data = new Windows.ApplicationModel.DataTransfer.DataPackage();
        data.SetText(text);
        Windows.ApplicationModel.DataTransfer.Clipboard.SetContent(data);
    }

    // ---- "More options": the real Windows menu at the pointer ----------------------------------------

    private void ShowNativeMenu(IReadOnlyList<string> paths)
    {
        GetCursorPos(out var pt);
        using var menu = NativeContextMenu.Create(paths, extended: true);
        if (menu is null) { ShowBanner("The Windows menu isn't available for this selection."); return; }
        if (menu.Show(WindowNative.GetWindowHandle(this), pt.X, pt.Y) == ContextMenuResult.RenameRequested) BeginRenameSelection();
        _ = RefreshAsync(); // the command may have changed things (the watcher catches the rest)
    }

    private void ShowNativeBackgroundMenu()
    {
        if (tree.Folder is not { } folder) return;
        GetCursorPos(out var pt);
        using var menu = NativeContextMenu.CreateForBackground(folder);
        if (menu is null) { ShowBanner("The Windows menu isn't available here."); return; }
        menu.Show(WindowNative.GetWindowHandle(this), pt.X, pt.Y);
        _ = RefreshAsync();
    }

    // ---- menu building -------------------------------------------------------------------------------

    private static MenuFlyout NewMenu()
    {
        var menu = new MenuFlyout();
        var style = new Style(typeof(MenuFlyoutPresenter));
        style.Setters.Add(new Setter(Control.CornerRadiusProperty, new CornerRadius(10)));
        style.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(4)));
        menu.MenuFlyoutPresenterStyle = style;
        return menu;
    }

    private static FontIcon Glyph(string glyph) => new() { Glyph = glyph };

    private static MenuFlyoutItem Item(string text, string? glyph, Action action, string? shortcut = null)
    {
        var item = new MenuFlyoutItem { Text = text };
        if (glyph is not null) item.Icon = Glyph(glyph);
        if (shortcut is not null) item.KeyboardAcceleratorTextOverride = shortcut;
        item.Click += (_, _) => action();
        return item;
    }

    private static void Add(MenuFlyout menu, string text, string glyph, Action action, string? shortcut = null) =>
        menu.Items.Add(Item(text, glyph, action, shortcut));

    [StructLayout(LayoutKind.Sequential)] private struct POINT { public int X, Y; }
    [DllImport("user32.dll")] private static extern bool GetCursorPos(out POINT pt);
}
