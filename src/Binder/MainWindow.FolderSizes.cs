using Binder.Core.Model;
using Binder.Core.Places;
using Microsoft.UI.Xaml;

namespace Binder;

/// <summary>
/// Calculate All Sizes (Sort menu): folder rows show their total size, worked out in the background two at a
/// time as rows appear, and cached until something below the folder changes.
/// </summary>
public sealed partial class MainWindow
{
    private static readonly FolderSizeCache SizeCache = new();
    private static readonly SemaphoreSlim SizeSlots = new(2, 2);
    private CancellationTokenSource sizeWork = new();

    private void CalculateSizesClick(object sender, RoutedEventArgs e)
    {
        settings.CalculateFolderSizes = CalculateSizesItem.IsChecked;
        SaveSettings();
        sizeWork.Cancel();
        sizeWork = new CancellationTokenSource();
        foreach (var vm in rows) { vm.FolderSizeRequested = false; if (!settings.CalculateFolderSizes) vm.FolderSize = null; }
        if (settings.CalculateFolderSizes)
            foreach (var vm in rows) if (ActiveList.ContainerFromItem(vm) is not null) RequestFolderSize(vm);
    }

    /// <summary>For a realized folder row, when Calculate All Sizes is on.</summary>
    private void RequestFolderSize(RowVm vm)
    {
        if (!settings.CalculateFolderSizes || vm.IsNote || !vm.Entry.IsFolder || vm.FolderSizeRequested) return;
        string path = vm.Entry.Path;
        if (Location.KindOf(path) != LocationKind.Folder || path.TrimEnd('\\').Length <= 2) return; // not drives: far too slow
        vm.FolderSizeRequested = true;
        if (SizeCache.TryGet(path, out var known)) { vm.FolderSize = known; return; }
        var ct = sizeWork.Token;
        _ = Work();
        async Task Work()
        {
            try
            {
                await SizeSlots.WaitAsync(ct);
                long? size;
                try { size = await FolderSizer.SizeAsync(path, ct); }
                finally { SizeSlots.Release(); }
                SizeCache.Set(path, size);
                vm.FolderSize = size;
            }
            catch (OperationCanceledException) { vm.FolderSizeRequested = false; }
        }
    }

    /// <summary>After a change on disk: totals of the shown folders may be stale.</summary>
    private void ForgetFolderSizes()
    {
        if (!settings.CalculateFolderSizes) return;
        foreach (var vm in rows.Where(r => !r.IsNote && r.Entry.IsFolder))
        {
            SizeCache.Invalidate(vm.Entry.Path);
            vm.FolderSizeRequested = false;
            if (ActiveList.ContainerFromItem(vm) is not null) RequestFolderSize(vm);
        }
    }
}
