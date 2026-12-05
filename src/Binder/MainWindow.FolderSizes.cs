using Binder.Core.Model;
using Binder.Core.Places;
using Microsoft.UI.Xaml;

namespace Binder;

/// <summary>
/// Calculate All Sizes (Sort menu): folder rows show their total size, worked out in the background two at a
/// time as rows appear, and cached until something below the folder changes. Work for a folder that's no
/// longer shown is cancelled, and changes on disk are gathered for a moment before totals are worked out again.
/// </summary>
public sealed partial class MainWindow
{
    private static readonly FolderSizeCache SizeCache = new();
    private static readonly SemaphoreSlim SizeSlots = new(2, 2);
    private CancellationTokenSource sizeWork = new();
    private Microsoft.UI.Dispatching.DispatcherQueueTimer? sizeRecheck;

    private void CalculateSizesClick(object sender, RoutedEventArgs e) => SetCalculateSizes(CalculateSizesItem.IsChecked);

    private void SetCalculateSizes(bool on)
    {
        settings.CalculateFolderSizes = on;
        CalculateSizesItem.IsChecked = on;
        SaveSettings();
        RestartFolderSizes();
        if (!settings.CalculateFolderSizes) foreach (var vm in rows) vm.FolderSize = null;
        else foreach (var vm in rows) if (ActiveList.ContainerFromItem(vm) is not null) RequestFolderSize(vm);
    }

    /// <summary>Cancels every running and queued total (on navigation and when the setting changes).</summary>
    private void RestartFolderSizes()
    {
        sizeWork.Cancel();
        sizeWork.Dispose();
        sizeWork = new CancellationTokenSource();
        sizeRecheck?.Stop();
        foreach (var vm in rows) vm.FolderSizeRequested = false;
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
                if (ct.IsCancellationRequested) return; // a newer request owns this folder now
                SizeCache.Set(path, size);
                vm.FolderSize = size;
            }
            catch (OperationCanceledException) { vm.FolderSizeRequested = false; }
        }
    }

    /// <summary>After a change on disk: totals of the shown folders may be stale. Busy folders change often, so
    /// the changes are gathered for two seconds before anything is worked out again.</summary>
    private void ForgetFolderSizes()
    {
        if (!settings.CalculateFolderSizes) return;
        if (sizeRecheck is null)
        {
            sizeRecheck = DispatcherQueue.CreateTimer();
            sizeRecheck.Interval = TimeSpan.FromSeconds(2);
            sizeRecheck.IsRepeating = false;
            sizeRecheck.Tick += (_, _) =>
            {
                var folders = rows.Where(r => !r.IsNote && r.Entry.IsFolder).ToList();
                RestartFolderSizes();
                foreach (var vm in folders)
                {
                    SizeCache.Invalidate(vm.Entry.Path);
                    if (ActiveList.ContainerFromItem(vm) is not null) RequestFolderSize(vm);
                }
            };
        }
        sizeRecheck.Stop();
        sizeRecheck.Start();
    }
}
