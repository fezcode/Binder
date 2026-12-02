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
                FileList.SelectedItems.Clear();
                FileList.SelectedItem = vm;
            }
            ItemMenu().ShowAt(FileList, new FlyoutShowOptions { Position = e.GetPosition(FileList) });
        }
        else
        {
            FileList.SelectedItems.Clear();
            BackgroundMenu().ShowAt(FileList, new FlyoutShowOptions { Position = e.GetPosition(FileList) });
        }
    }

    private MenuFlyout ItemMenu()
    {
        var selected = rows.Where(r => r.IsSelected && !r.IsNote).ToList();
        bool single = selected.Count == 1;
        bool canPaste = FileClipboard.HasFiles();
        var menu = NewMenu();
        Add(menu, "Open", "", OpenSelection);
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
        Add(menu, "Move to Recycle Bin", "", () => Fire(() => DeleteSelectionAsync(permanent: false)), "Delete");
        menu.Items.Add(new MenuFlyoutSeparator());
        Add(menu, "Compress to ZIP", "", () => Fire(() => CompressSelectionAsync()));
        Add(menu, "Copy Path", "", CopySelectedPaths);
        if (single) Add(menu, "Properties", "", () => ShowProperties(selected[0].Entry.Path));
        menu.Items.Add(new MenuFlyoutSeparator());
        Add(menu, "More options", "", () => ShowNativeMenu(selected.Select(r => r.Entry.Path).ToList()));
        return menu;
    }

    private MenuFlyout BackgroundMenu()
    {
        var menu = NewMenu();
        Add(menu, "New Folder", "", () => Fire(() => NewItemAsync(folderItem: true)), "Ctrl+Shift+N");
        Add(menu, "New Text Document", "", () => Fire(() => NewItemAsync(folderItem: false)));
        if (FileClipboard.HasFiles()) Add(menu, "Paste", "", () => Fire(() => PasteAsync(intoSelectedFolder: false)), "Ctrl+V");
        if (operations.CanUndo) Add(menu, operations.UndoLabel!, "", () => Fire(() => operations.UndoAsync()), "Ctrl+Z");
        menu.Items.Add(new MenuFlyoutSeparator());
        Add(menu, "Copy Path", "", () => CopyText(tree.Folder));
        Add(menu, "Open in Terminal", "", () => OpenTerminalClick(this, new RoutedEventArgs()));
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
