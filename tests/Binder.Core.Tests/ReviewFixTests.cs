using Binder.Core.Model;
using Binder.Core.Shell;
using Binder.Core.Watching;

namespace Binder.Core.Tests;

/// <summary>Regression tests for the final-review findings (C1, I1, I3, I4, I6).</summary>
[Collection(DiskHeavy.Name)]
public class ReviewFixTests
{
    // C1: watching a folder must not stop other programs renaming its ancestors.
    [Fact]
    public async Task Watcher_DoesNotBlockRenamingAncestor()
    {
        using var t = new TempTree();
        string deep = t.Dir(@"a\b\c");
        using var w = new FolderWatcher(TimeSpan.FromMilliseconds(100));
        int raised = 0;
        w.Changed += () => Interlocked.Increment(ref raised);
        w.Watch([deep, Path.Combine(t.Root, "a", "b")]);
        await Task.Delay(200);
        Directory.Move(Path.Combine(t.Root, "a"), Path.Combine(t.Root, "renamed"));
        await Task.Delay(800);
        Assert.True(raised >= 1, "renaming an ancestor of a watched folder should be reported");
    }

    // C1: still reports ordinary changes inside a watched folder, and not changes elsewhere.
    [Fact]
    public async Task Watcher_ReportsOnlyWatchedFolders()
    {
        using var t = new TempTree();
        string watched = t.Dir("watched"), other = t.Dir("other");
        using var w = new FolderWatcher(TimeSpan.FromMilliseconds(100));
        int raised = 0;
        w.Changed += () => Interlocked.Increment(ref raised);
        w.Watch([watched]);
        await Task.Delay(200);
        File.WriteAllText(Path.Combine(other, "x.txt"), "x");
        await Task.Delay(500);
        Assert.Equal(0, raised);
        File.WriteAllText(Path.Combine(watched, "y.txt"), "y");
        await Task.Delay(600);
        Assert.Equal(1, raised);
    }

    // I1: SendInput rejects anything but the real x64 INPUT size.
    [Fact]
    public void SnapLayouts_InputStructIsNativeSize() => Assert.Equal(IntPtr.Size == 8 ? 40 : 28, SnapLayouts.InputSize);

    // I3: I/O failures other than denied/missing become an Error status with the reason.
    [Fact]
    public async Task Read_IOError_ReturnsErrorWithMessage()
    {
        using var t = new TempTree();
        var reader = new FolderReader(new KindProvider(), (_, _) => throw new IOException("The network name is no longer available."));
        var r = await reader.ReadAsync(t.Root, false, default);
        Assert.Equal(ReadStatus.Error, r.Status);
        Assert.Contains("network name", r.Message);
        Assert.Empty(r.Entries);
    }

    [Fact]
    public void Tree_ErrorChildrenShowErrorNote()
    {
        var tree = new ExpandableTree();
        var dir = new FileEntry(@"C:\x\d", "d", true, null, DateTime.Now, "Folder", false);
        tree.SetRoot(@"C:\x", [dir]);
        tree.Expand(dir.Path);
        tree.SetChildren(dir.Path, ReadResult.Failed("boom"));
        Assert.Equal(RowNote.Error, tree.Rows[1].Note);
    }

    // I4: a batch of tree changes rebuilds once.
    [Fact]
    public void Tree_BatchRebuildsOnce()
    {
        var tree = new ExpandableTree();
        var a = new FileEntry(@"C:\x\a", "a", true, null, DateTime.Now, "Folder", false);
        var b = new FileEntry(@"C:\x\b", "b", true, null, DateTime.Now, "Folder", false);
        tree.SetRoot(@"C:\x", [a, b]);
        int raised = 0;
        tree.RowsChanged += () => raised++;
        using (tree.Batch())
        {
            tree.Expand(a.Path);
            tree.SetChildren(a.Path, new ReadResult([], ReadStatus.Ok));
            tree.Expand(b.Path);
            tree.SetChildren(b.Path, new ReadResult([], ReadStatus.Ok));
        }
        Assert.Equal(1, raised);
        Assert.Equal(4, tree.Rows.Count);
    }

    // I6: a refresh that moves one row is an in-place edit, not a reset.
    [Fact]
    public void RowDiff_SmallReorderIsInPlace()
    {
        var old = Enumerable.Range(0, 50).Select(i => "k" + i).ToList();
        var @new = old.ToList();
        @new.Remove("k10");
        @new.Add("k10"); // e.g. sorted by date and k10 was just saved
        var plan = RowDiff.Compute(old, @new);
        Assert.False(plan.Reset);
        var list = old.ToList();
        foreach (int i in plan.RemoveAt) list.RemoveAt(i);
        foreach (int i in plan.InsertAt) list.Insert(i, @new[i]);
        Assert.Equal(@new, list);
    }
}
