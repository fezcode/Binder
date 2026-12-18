using Binder.Core.Places;
using System.Runtime.InteropServices;
using Binder.Core.Operations;
using Binder.Core.Shell;
using WinRT.Interop;

namespace Binder;

/// <summary>File commands shared by the keyboard, the context menus and drag-and-drop.</summary>
public sealed partial class MainWindow
{
    private readonly HashSet<string> cutPaths = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Runs a command started from a key or menu: failures are logged and shown, never silently lost.</summary>
    private async void Fire(Func<Task> command)
    {
        StopPreviewPlayer(); // a playing preview holds its file open; file commands need it free
        try { await command(); }
        catch (Exception e)
        {
            App.Log("Command", e);
            ShowBanner($"Something went wrong: {e.Message}");
        }
    }

    /// <summary>The selected items (note rows excluded), in list order.</summary>
    private List<string> SelectedPaths() =>
        rows.Where(r => r.IsSelected && !r.IsNote).Select(r => r.Entry.Path).ToList();

    /// <summary>A single selected folder (paste/new go into it from its own menu), otherwise the folder on screen.</summary>
    private string? TargetFolder(bool preferSelectedFolder)
    {
        if (preferSelectedFolder && rows.Where(r => r.IsSelected && !r.IsNote).ToList() is [{ Entry.IsFolder: true } only]
            && Location.IsWritable(only.Entry.Path))
            return only.Entry.Path;
        // Virtual places, archives and search results don't take new items.
        return tree.Folder is { } f && Location.IsWritable(f) ? f : null;
    }

    private LocationKind CurrentKind => tree.Folder is { } f ? Location.KindOf(f) : LocationKind.Folder;

    /// <summary>
    /// Rename, cut, duplicate, delete and drag-out act on real items only: not inside the Recycle Bin (its $R files
    /// belong to $I records), a ZIP, or This PC / Network / Shared (rows there are drives, shares and shortcut targets).
    /// </summary>
    private bool CanModifySelection(string action)
    {
        if (CurrentKind is LocationKind.Folder or LocationKind.Search or LocationKind.Recents or LocationKind.Tag or LocationKind.Remote) return true;
        ShowBanner($"{action} isn't available here.");
        return false;
    }

    private void CopySelection(bool cut)
    {
        var paths = SelectedPaths();
        if (paths.Count == 0) return;
        if (CurrentKind is LocationKind.Recycle or LocationKind.Zip || (cut && !CanModifySelection("Cut"))) { if (!cut) ShowBanner("Copy isn't available here."); return; }
        if (!FileClipboard.SetFiles(paths, cut)) { ShowBanner("The clipboard is busy. Try again."); return; }
        MarkCut(cut ? paths : []);
    }

    private void MarkCut(IReadOnlyCollection<string> paths)
    {
        cutPaths.Clear();
        foreach (var p in paths) cutPaths.Add(p);
        foreach (var vm in rows) vm.IsCut = !vm.IsNote && cutPaths.Contains(vm.Entry.Path);
    }

    private async Task PasteAsync(bool intoSelectedFolder)
    {
        if (FileClipboard.GetFiles() is not { } clip || clip.Paths.Count == 0 || TargetFolder(intoSelectedFolder) is not { } target) return;
        await operations.CopyOrMoveAsync(clip.Cut ? TransferKind.Move : TransferKind.Copy, clip.Paths, target);
        if (clip.Cut)
        {
            FileClipboard.Clear(); // a cut can be pasted once (Explorer behaviour)
            MarkCut([]);
        }
    }

    private Task DuplicateAsync() => SelectedPaths() is { Count: > 0 } p && CanModifySelection("Duplicate") ? operations.DuplicateAsync(p) : Task.CompletedTask;

    private Task DeleteSelectionAsync(bool permanent)
    {
        var paths = SelectedPaths();
        if (paths.Count == 0) return Task.CompletedTask;
        if (paths.All(Location.IsRemote)) return operations.DeleteRemoteAsync(paths); // also from server search results: permanent
        if (paths.Any(Location.IsRemote)) { ShowBanner("Delete items on a server and on this PC separately."); return Task.CompletedTask; }
        switch (CurrentKind)
        {
            case LocationKind.Recycle: return operations.DeleteRecycledAsync(paths); // already in the bin: delete permanently
            case LocationKind.Zip: ShowBanner("Items inside an archive can't be deleted here."); return Task.CompletedTask;
            case LocationKind.Remote: return operations.DeleteRemoteAsync(paths); // permanent either way: servers have no bin
            case LocationKind.Folder or LocationKind.Search or LocationKind.Recents or LocationKind.Tag: return operations.DeleteAsync(paths, permanent);
            default: ShowBanner("These items can't be deleted here."); return Task.CompletedTask;
        }
    }

    private async Task NewItemAsync(bool folderItem)
    {
        if (TargetFolder(preferSelectedFolder: false) is not { } folder) return;
        if (await operations.NewItemAsync(folder, folderItem) is { } created && rows.FirstOrDefault(r => !r.IsNote && string.Equals(r.Entry.Path, created, StringComparison.OrdinalIgnoreCase)) is { } vm)
            BeginRename(vm);
    }

    private Task CompressSelectionAsync() => SelectedPaths() is { Count: > 0 } p ? operations.CompressAsync(p) : Task.CompletedTask;

    private void ShowProperties(string path)
    {
        if (Location.IsRemote(path)) { ShowBanner("Properties aren't available for items on servers."); return; }
        if (!SHObjectProperties(WindowNative.GetWindowHandle(this), 0x2 /* SHOP_FILEPATH */, path, null))
            ShowBanner($"Couldn't show properties for “{Path.GetFileName(path)}”.");
    }

    private void OpenSelection()
    {
        var selected = rows.Where(r => r.IsSelected && !r.IsNote).ToList();
        if (selected is [var one]) Open(one);
        else foreach (var vm in selected.Where(v => !v.Entry.IsFolder)) Open(vm);
    }

    private void OpenWithSelection()
    {
        if (SelectedPaths() is [var path] && Launcher.OpenWith(path) is { } error) ShowBanner(error);
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern bool SHObjectProperties(nint hwnd, uint type, string obj, string? page);
}
