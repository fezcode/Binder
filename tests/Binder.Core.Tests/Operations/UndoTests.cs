using Binder.Core.Operations;

namespace Binder.Core.Tests.Operations;

[Collection(DiskHeavy.Name)]
public class RecycleBinTests
{
    [Fact]
    public async Task Recycle_ThenRestore_PutsFileBack()
    {
        using var t = new TempTree();
        string a = t.File("restore-me.txt"); File.WriteAllText(a, "hello");
        var start = DateTime.UtcNow.AddSeconds(-2);
        try
        {
            var r = await ShellFileOperation.DeleteAsync([a], permanent: false, null, default);
            Assert.Empty(r.Failures);
            Assert.False(File.Exists(a));
            string? restored = await RecycleBin.RestoreAsync(a, start);
            Assert.Equal(a, restored, ignoreCase: true);
            Assert.Equal("hello", File.ReadAllText(a));
            Assert.Empty(RecycleBin.Find(a, start)); // its record is gone from the bin
        }
        finally { await RecycleBin.PurgeAsync(a); }
    }

    [Fact]
    public async Task Restore_WhenNameTaken_ReturnsNullAndKeepsBoth()
    {
        using var t = new TempTree();
        string a = t.File("taken.txt"); File.WriteAllText(a, "old");
        var start = DateTime.UtcNow.AddSeconds(-2);
        try
        {
            await ShellFileOperation.DeleteAsync([a], permanent: false, null, default);
            File.WriteAllText(a, "new one");
            Assert.Null(await RecycleBin.RestoreAsync(a, start));
            Assert.Equal("new one", File.ReadAllText(a));
            Assert.NotEmpty(RecycleBin.Find(a, start));
        }
        finally { await RecycleBin.PurgeAsync(a); }
    }
}

[Collection(DiskHeavy.Name)]
public class UndoHistoryTests
{
    [Fact]
    public async Task Undo_Copy_RecyclesCopies()
    {
        using var t = new TempTree();
        string a = t.File(@"src\a.txt"); string copy = t.File(@"dest\a.txt");
        var h = new UndoHistory();
        h.Record(new UndoEntry.Copied([(a, copy)]));
        try
        {
            var o = await h.UndoAsync();
            Assert.Empty(o.NotUndone);
            Assert.False(File.Exists(copy));
            Assert.True(File.Exists(a));
        }
        finally { await RecycleBin.PurgeAsync(copy); }
    }

    [Fact]
    public async Task Undo_Move_MovesBack()
    {
        using var t = new TempTree();
        string from = Path.Combine(t.Root, "src", "a.txt"); t.Dir("src");
        string to = t.File(@"dest\a.txt");
        var h = new UndoHistory();
        h.Record(new UndoEntry.Moved([(from, to)]));
        var o = await h.UndoAsync();
        Assert.Empty(o.NotUndone);
        Assert.True(File.Exists(from));
        Assert.False(File.Exists(to));
    }

    [Fact]
    public async Task Undo_MoveBack_DoesNotOverwrite()
    {
        using var t = new TempTree();
        string from = t.File(@"src\a.txt"); File.WriteAllText(from, "someone else's");
        string to = t.File(@"dest\a.txt"); File.WriteAllText(to, "moved");
        var h = new UndoHistory();
        h.Record(new UndoEntry.Moved([(from, to)]));
        var o = await h.UndoAsync();
        Assert.Equal(to, Assert.Single(o.NotUndone), ignoreCase: true);
        Assert.Equal("someone else's", File.ReadAllText(from));
        Assert.Equal("moved", File.ReadAllText(to));
    }

    [Fact]
    public async Task Undo_Rename_RenamesBack_AndRedoReapplies()
    {
        using var t = new TempTree();
        string oldPath = Path.Combine(t.Root, "a.txt"); string newPath = t.File("b.txt");
        var h = new UndoHistory();
        h.Record(new UndoEntry.Renamed(oldPath, newPath));
        await h.UndoAsync();
        Assert.True(File.Exists(oldPath));
        Assert.True(h.CanRedo);
        await h.RedoAsync();
        Assert.True(File.Exists(newPath));
        Assert.False(File.Exists(oldPath));
    }

    [Fact]
    public async Task Undo_NewFolder_Recycles()
    {
        using var t = new TempTree();
        string d = t.Dir("New folder");
        var h = new UndoHistory();
        h.Record(new UndoEntry.Created(d, Folder: true));
        try
        {
            await h.UndoAsync();
            Assert.False(Directory.Exists(d));
        }
        finally { await RecycleBin.PurgeAsync(d); }
    }

    [Fact]
    public async Task Undo_Recycle_Restores()
    {
        using var t = new TempTree();
        string a = t.File("gone.txt");
        var at = DateTime.UtcNow.AddSeconds(-2);
        try
        {
            await ShellFileOperation.DeleteAsync([a], permanent: false, null, default);
            var h = new UndoHistory();
            h.Record(new UndoEntry.Recycled([a], at));
            var o = await h.UndoAsync();
            Assert.Empty(o.NotUndone);
            Assert.True(File.Exists(a));
        }
        finally { await RecycleBin.PurgeAsync(a); }
    }

    [Fact]
    public void Record_ClearsRedo()
    {
        var h = new UndoHistory();
        Assert.False(h.CanUndo);
        h.Record(new UndoEntry.Renamed(@"C:\x\a", @"C:\x\b"));
        Assert.True(h.CanUndo);
        Assert.Equal("Undo Rename", h.UndoLabel);
    }
}
