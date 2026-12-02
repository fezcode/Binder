using Binder.Core.Operations;

namespace Binder.Core.Tests.Operations;

[Collection(DiskHeavy.Name)]
public class ShellFileOperationTests
{
    private static TransferPlan One(TransferKind kind, string source, string dest, string? newName = null, bool overwrite = false) =>
        new([new PlannedOp(kind, source, dest, newName, overwrite)], null, []);

    [Fact]
    public async Task Copy_File_CreatesCopyAndReportsDone()
    {
        using var t = new TempTree();
        string a = t.File(@"src\a.txt", 10); string dest = t.Dir("dest");
        var r = await ShellFileOperation.TransferAsync(One(TransferKind.Copy, a, dest), null, default);
        Assert.Empty(r.Failures);
        Assert.False(r.Cancelled);
        Assert.True(File.Exists(Path.Combine(dest, "a.txt")));
        Assert.True(File.Exists(a));
        var (from, to) = Assert.Single(r.Done);
        Assert.Equal(a, from, ignoreCase: true);
        Assert.Equal(Path.Combine(dest, "a.txt"), to, ignoreCase: true);
    }

    [Fact]
    public async Task Move_Folder_MovesTree()
    {
        using var t = new TempTree();
        string d = t.Dir(@"src\D"); t.File(@"src\D\inner\x.txt"); string dest = t.Dir("dest");
        var r = await ShellFileOperation.TransferAsync(One(TransferKind.Move, d, dest), null, default);
        Assert.Empty(r.Failures);
        Assert.False(Directory.Exists(d));
        Assert.True(File.Exists(Path.Combine(dest, "D", "inner", "x.txt")));
    }

    [Fact]
    public async Task Copy_WithNewName_UsesIt()
    {
        using var t = new TempTree();
        string a = t.File(@"src\a.txt");
        string src = Path.Combine(t.Root, "src");
        await ShellFileOperation.TransferAsync(One(TransferKind.Copy, a, src, "a - Copy.txt"), null, default);
        Assert.True(File.Exists(Path.Combine(src, "a - Copy.txt")));
    }

    [Fact]
    public async Task Copy_OverwriteOp_ReplacesContent()
    {
        using var t = new TempTree();
        string a = t.File(@"src\a.txt"); File.WriteAllText(a, "new");
        string old = t.File(@"dest\a.txt"); File.WriteAllText(old, "old");
        var r = await ShellFileOperation.TransferAsync(One(TransferKind.Copy, a, Path.GetDirectoryName(old)!, overwrite: true), null, default);
        Assert.Empty(r.Failures);
        Assert.Equal("new", File.ReadAllText(old));
    }

    [Fact]
    public async Task Copy_RuntimeClash_IsNeverSilentlyOverwritten()
    {
        using var t = new TempTree();
        string a = t.File(@"src\a.txt"); File.WriteAllText(a, "mine");
        string dest = t.Dir("dest");
        var plan = One(TransferKind.Copy, a, dest); // planned with no clash…
        File.WriteAllText(Path.Combine(dest, "a.txt"), "theirs"); // …then another app creates one
        ShellFileOperation.RenameOnCollisionForTests = true;
        try { await ShellFileOperation.TransferAsync(plan, null, default); }
        finally { ShellFileOperation.RenameOnCollisionForTests = false; }
        Assert.Equal("theirs", File.ReadAllText(Path.Combine(dest, "a.txt")));
        Assert.Contains(Directory.GetFiles(dest), f => File.ReadAllText(f) == "mine");
    }

    [Fact]
    public async Task Move_LockedFile_ReportsFailureAndKeepsSource()
    {
        using var t = new TempTree();
        string a = t.File(@"src\a.txt", 5); string dest = t.Dir("dest");
        OpResult r;
        using (new FileStream(a, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            r = await ShellFileOperation.TransferAsync(One(TransferKind.Move, a, dest), null, default);
        Assert.Single(r.Failures);
        Assert.True(File.Exists(a));
    }

    [Fact]
    public async Task Rename_ChangesName()
    {
        using var t = new TempTree();
        string a = t.File("a.txt");
        var r = await ShellFileOperation.RenameAsync(a, "b.txt");
        Assert.Empty(r.Failures);
        Assert.True(File.Exists(Path.Combine(t.Root, "b.txt")));
        Assert.False(File.Exists(a));
        Assert.Equal(Path.Combine(t.Root, "b.txt"), Assert.Single(r.Done).To, ignoreCase: true);
    }

    [Fact]
    public async Task NewItem_FolderAndFile()
    {
        using var t = new TempTree();
        var folder = await ShellFileOperation.NewItemAsync(t.Root, "New folder", folderItem: true);
        var file = await ShellFileOperation.NewItemAsync(t.Root, "New Text Document.txt", folderItem: false);
        Assert.True(Directory.Exists(Path.Combine(t.Root, "New folder")));
        Assert.True(File.Exists(Path.Combine(t.Root, "New Text Document.txt")));
        Assert.Single(folder.Done);
        Assert.Single(file.Done);
    }

    [Fact]
    public async Task Delete_Permanent_RemovesItem()
    {
        using var t = new TempTree();
        string a = t.File("a.txt"); string d = t.Dir("d"); t.File(@"d\x.txt");
        var r = await ShellFileOperation.DeleteAsync([a, d], permanent: true, null, default);
        Assert.Empty(r.Failures);
        Assert.False(File.Exists(a));
        Assert.False(Directory.Exists(d));
    }

    [Fact]
    public async Task Transfer_Cancelled_StopsEarly()
    {
        using var t = new TempTree();
        var ops = Enumerable.Range(0, 200).Select(i => new PlannedOp(TransferKind.Copy, t.File($@"src\f{i}.txt", 1000), Path.Combine(t.Root, "dest"), null, false)).ToList();
        Directory.CreateDirectory(Path.Combine(t.Root, "dest"));
        using var cts = new CancellationTokenSource();
        var progress = new SyncProgress(_ => cts.Cancel());
        var r = await ShellFileOperation.TransferAsync(new TransferPlan(ops, null, []), progress, cts.Token);
        Assert.True(r.Cancelled);
        Assert.True(Directory.GetFiles(Path.Combine(t.Root, "dest")).Length < 200);
    }

    [Fact]
    public async Task Progress_ReachesTotal()
    {
        using var t = new TempTree();
        var ops = Enumerable.Range(0, 5).Select(i => new PlannedOp(TransferKind.Copy, t.File($@"src\f{i}.txt", 10), Path.Combine(t.Root, "dest"), null, false)).ToList();
        Directory.CreateDirectory(Path.Combine(t.Root, "dest"));
        OpProgress? last = null;
        await ShellFileOperation.TransferAsync(new TransferPlan(ops, null, []), new SyncProgress(p => last = p), default);
        Assert.NotNull(last);
        Assert.Equal(5, last!.TotalItems);
        Assert.Equal(5, last.DoneItems);
    }

    [Fact]
    public async Task MergeMove_RemovesEmptiedSourceFolder()
    {
        using var t = new TempTree();
        string srcX = t.Dir(@"src\X"); string b = t.File(@"src\X\b.txt"); string destX = t.Dir(@"dest\X");
        var plan = new TransferPlan([new PlannedOp(TransferKind.Move, b, destX, null, false)], null, [srcX]);
        await ShellFileOperation.TransferAsync(plan, null, default, permanentRemoveForTests: true);
        Assert.True(File.Exists(Path.Combine(destX, "b.txt")));
        Assert.False(Directory.Exists(srcX));
    }

    /// <summary>IProgress that reports synchronously on the calling thread.</summary>
    private sealed class SyncProgress(Action<OpProgress> report) : IProgress<OpProgress>
    {
        public void Report(OpProgress value) => report(value);
    }
}
