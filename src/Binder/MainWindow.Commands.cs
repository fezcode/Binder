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
        if (preferSelectedFolder && rows.Where(r => r.IsSelected && !r.IsNote).ToList() is [{ Entry.IsFolder: true } only])
            return only.Entry.Path;
        return tree.Folder;
    }

    private void CopySelection(bool cut)
    {
        var paths = SelectedPaths();
        if (paths.Count == 0) return;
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

    private Task DuplicateAsync() => SelectedPaths() is { Count: > 0 } p ? operations.DuplicateAsync(p) : Task.CompletedTask;

    private Task DeleteSelectionAsync(bool permanent) =>
        SelectedPaths() is { Count: > 0 } p ? operations.DeleteAsync(p, permanent) : Task.CompletedTask;

    private async Task NewItemAsync(bool folderItem)
    {
        if (tree.Folder is not { } folder) return;
        if (await operations.NewItemAsync(folder, folderItem) is { } created && rows.FirstOrDefault(r => !r.IsNote && string.Equals(r.Entry.Path, created, StringComparison.OrdinalIgnoreCase)) is { } vm)
            BeginRename(vm);
    }

    private Task CompressSelectionAsync() => SelectedPaths() is { Count: > 0 } p ? operations.CompressAsync(p) : Task.CompletedTask;

    private void ShowProperties(string path)
    {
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
