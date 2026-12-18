using Binder.Core.Places;
using Binder.Core.Operations;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.ApplicationModel.DataTransfer;
using Windows.ApplicationModel.DataTransfer.DragDrop;
using Windows.Storage;

namespace Binder;

/// <summary>
/// Drag and drop with Explorer's rules: same drive moves, another drive copies; Ctrl forces copy, Shift
/// forces move. Drops land on the folder row under the pointer, a sidebar item, a path segment, or the
/// folder on screen. Dragging out offers real files to Explorer, the desktop and other apps.
/// </summary>
public sealed partial class MainWindow
{
    private const string InternalFormat = "Binder.Paths";
    private RowVm? dropRow;

    // ---- drag out -------------------------------------------------------------------------------------

    private void FileListDragItemsStarting(object sender, DragItemsStartingEventArgs e)
    {
        if (MarqueeBusy) { e.Cancel = true; return; } // a press outside icon and name draws a selection box instead
        var paths = e.Items.OfType<RowVm>().Where(r => !r.IsNote).Select(r => r.Entry.Path).ToList();
        if (paths.Count == 0 || CurrentKind is not (LocationKind.Folder or LocationKind.Search or LocationKind.Recents or LocationKind.Tag or LocationKind.Remote)) { e.Cancel = true; return; }
        // Fast path for drops inside Binder. NUL separates the paths: no path can contain it (a server's file name can
        // contain a line break, which once split one dragged name into two paths).
        e.Data.Properties[InternalFormat] = string.Join('\0', paths);
        e.Data.RequestedOperation = DataPackageOperation.Copy | DataPackageOperation.Move;
        if (paths.All(Location.IsRemote))
        {
            // Server files go to other apps as streamed files: downloaded only when dropped, straight into the target.
            // Copy only (the server keeps them); folders aren't offered.
            e.Data.RequestedOperation = DataPackageOperation.Copy;
            OfferServerFiles(e.Data, e.Items.OfType<RowVm>().Where(r => !r.IsNote && !r.Entry.IsFolder).Select(r => r.Entry).ToList());
            return;
        }
        if (paths.Any(Location.IsRemote)) return;
        // Other apps get real StorageItems, created only if they actually ask for them.
        e.Data.SetDataProvider(StandardDataFormats.StorageItems, async request =>
        {
            var deferral = request.GetDeferral();
            try
            {
                var items = new List<IStorageItem>();
                foreach (var p in paths)
                {
                    try { items.Add(Directory.Exists(p) ? await StorageFolder.GetFolderFromPathAsync(p) : await StorageFile.GetFileFromPathAsync(p)); }
                    catch (Exception ex) when (ex is FileNotFoundException or UnauthorizedAccessException or ArgumentException) { }
                }
                // Windows refuses an empty list (nothing dragged was a real file: Recycle Bin, ZIP or virtual rows),
                // and an exception here, inside an async callback, would take the whole app down.
                if (items.Count > 0) request.SetData(items);
            }
            catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or InvalidCastException or ArgumentException) { App.Log("drag", ex); }
            finally { deferral.Complete(); }
        });
    }

    // ---- drop in: the list ------------------------------------------------------------------------------

    private void FileListDragOver(object sender, DragEventArgs e)
    {
        var row = RowUnderPointer((UIElement)sender, e);
        var target = row is { IsNote: false, Entry.IsFolder: true } && Location.IsWritable(row.Entry.Path) ? row : null;
        if (dropRow != target)
        {
            if (dropRow is not null) dropRow.IsDropTarget = false;
            dropRow = target;
            if (target is not null) target.IsDropTarget = true;
            SpringTo(target?.Entry.Path);
        }
        Accept(e, target?.Entry.Path ?? TargetFolder(preferSelectedFolder: false));
    }

    /// <summary>The row under the pointer: hit-tested, since a list's drag events don't reliably come from the row.</summary>
    private static RowVm? RowUnderPointer(UIElement list, DragEventArgs e)
    {
        if ((e.OriginalSource as FrameworkElement)?.DataContext is RowVm direct) return direct;
        var point = e.GetPosition(null);
        foreach (var element in Microsoft.UI.Xaml.Media.VisualTreeHelper.FindElementsInHostCoordinates(point, list))
            if (element is FrameworkElement { DataContext: RowVm vm }) return vm;
        return null;
    }

    private void FileListDragLeave(object sender, DragEventArgs e) => ClearDropRow();

    private async void FileListDrop(object sender, DragEventArgs e)
    {
        string? target = dropRow?.Entry.Path ?? TargetFolder(preferSelectedFolder: false);
        ClearDropRow();
        await DropAsync(e, target);
    }

    private void ClearDropRow()
    {
        if (dropRow is not null) dropRow.IsDropTarget = false;
        dropRow = null;
        SpringTo(null);
    }

    // ---- spring-loaded folders: hold a drag over a folder and it opens -----------------------------------

    private DispatcherTimer? springTimer;
    private string? springTarget;

    /// <summary>(Re)starts the spring for <paramref name="folder"/>; null stops it.</summary>
    private void SpringTo(string? folder)
    {
        if (string.Equals(folder, springTarget, StringComparison.OrdinalIgnoreCase) && folder is not null) return;
        springTarget = folder;
        springTimer?.Stop();
        if (folder is null || string.Equals(folder.TrimEnd('\\'), tree.Folder?.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)) return;
        springTimer ??= CreateSpringTimer();
        springTimer.Start();
    }

    private DispatcherTimer CreateSpringTimer()
    {
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(900) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            if (springTarget is { } folder && Directory.Exists(folder))
            {
                springTarget = null;
                if (dropRow is not null) dropRow.IsDropTarget = false;
                dropRow = null;
                NavigateTo(folder); // the drag carries on into the opened folder
            }
        };
        return timer;
    }

    // ---- drop in: sidebar items and path segments ----------------------------------------------------

    /// <summary>Makes an element accept drops into the folder <paramref name="folder"/> returns.</summary>
    private void AttachDropTarget(UIElement element, Func<string?> folder)
    {
        element.AllowDrop = true;
        element.DragOver += (_, e) => { if (IsSidebarReorder(e)) return; Accept(e, folder()); SpringTo(folder()); };
        element.DragLeave += (_, _) => SpringTo(null);
        element.Drop += async (_, e) => { SpringTo(null); if (!IsSidebarReorder(e)) await DropAsync(e, folder()); };
    }

    // ---- shared ------------------------------------------------------------------------------------------

    private void Accept(DragEventArgs e, string? target)
    {
        if (target is null || !(e.DataView.Properties.ContainsKey(InternalFormat) || e.DataView.Contains(StandardDataFormats.StorageItems)))
        {
            e.AcceptedOperation = DataPackageOperation.None;
            return;
        }
        var (kind, reportMove) = Decide(e, SourcesFast(e), target);
        // A drag that offers Copy only (server files) still moves inside Binder: Binder does it, the cursor says Copy.
        e.AcceptedOperation = reportMove && e.DataView.RequestedOperation.HasFlag(DataPackageOperation.Move) ? DataPackageOperation.Move : DataPackageOperation.Copy;
        e.DragUIOverride.Caption = (kind == TransferKind.Copy ? "Copy to " : "Move to ") + FolderName(target);
        e.DragUIOverride.IsCaptionVisible = true;
    }

    private async Task DropAsync(DragEventArgs e, string? target)
    {
        if (target is null) return;
        var deferral = e.GetDeferral();
        try
        {
            var paths = SourcesFast(e);
            // Decided before external paths are known, exactly as during the drag (what the cursor promised).
            var (kind, _) = Decide(e, paths, target);
            if (paths.Count == 0 && e.DataView.Contains(StandardDataFormats.StorageItems))
                paths = (await e.DataView.GetStorageItemsAsync()).Select(i => i.Path).Where(p => !string.IsNullOrEmpty(p)).ToList();
            if (paths.Count == 0) return;
            if (DropRules.IsNoOp(paths, target)) return; // back into its own folder, or a folder onto itself
            Fire(() => operations.CopyOrMoveAsync(kind, paths, target));
        }
        finally { deferral.Complete(); }
    }

    private static List<string> SourcesFast(DragEventArgs e) =>
        e.DataView.Properties.TryGetValue(InternalFormat, out var v) && v is string s
            ? s.Split('\0', StringSplitOptions.RemoveEmptyEntries).ToList()
            : [];

    private static (TransferKind Kind, bool ReportMove) Decide(DragEventArgs e, IReadOnlyList<string> knownSources, string target) =>
        DropRules.ForDrop(e.Modifiers.HasFlag(DragDropModifiers.Control), e.Modifiers.HasFlag(DragDropModifiers.Shift),
            external: !e.DataView.Properties.ContainsKey(InternalFormat), knownSources, target);

    private static string FolderName(string folder) =>
        Path.GetFileName(folder.TrimEnd('\\')) is { Length: > 0 } n ? n : folder;
}
