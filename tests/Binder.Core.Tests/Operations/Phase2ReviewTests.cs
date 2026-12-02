using Binder.Core.Operations;

namespace Binder.Core.Tests.Operations;

/// <summary>Regression tests for the phase 2 final review (C1, I1–I6, promoted planner overwrite).</summary>
[Collection(DiskHeavy.Name)]
public class Phase2ReviewTests
{
    private sealed class Always(Resolution r) : IClashResolver
    {
        public List<Clash> Asked { get; } = [];
        public Task<(Resolution Choice, bool ApplyToAll)> ResolveAsync(Clash clash, CancellationToken ct)
        {
            Asked.Add(clash);
            return Task.FromResult((r, false));
        }
    }

    // C1: never "recycle" where there is no Recycle Bin — that silently destroys the file.
    [Fact]
    public void CanRecycle_LocalYes_UncNo()
    {
        Assert.True(RecycleBin.CanRecycle(Path.Combine(Path.GetTempPath(), "x.txt")));
        Assert.False(RecycleBin.CanRecycle(@"\\server\share\x.txt"));
    }

    [Fact]
    public async Task Recycle_WhereNoBin_RefusesInsteadOfDestroying()
    {
        using var t = new TempTree();
        string local = t.File("nobin.txt");
        string unc = @"\\127.0.0.1\" + local[0] + "$" + local[2..];
        if (!File.Exists(unc)) return; // admin shares unavailable on this machine
        var r = await ShellFileOperation.DeleteAsync([unc], permanent: false, null, default);
        Assert.True(File.Exists(local), "the file must survive");
        Assert.Single(r.Failures);
    }

    // I1: Done lists only the items that were asked for, not their nested children.
    [Fact]
    public async Task Copy_Folder_DoneHasOnlyTopLevel_AndUndoRedoWork()
    {
        using var t = new TempTree();
        string docs = t.Dir(@"src\Docs"); t.File(@"src\Docs\a.txt"); t.File(@"src\Docs\sub\b.txt");
        string dest = t.Dir("dest");
        var r = await ShellFileOperation.TransferAsync(new TransferPlan([new PlannedOp(TransferKind.Copy, docs, dest, null, false)], null, []), null, default);
        var pair = Assert.Single(r.Done);
        string copy = Path.Combine(dest, "Docs");
        Assert.Equal(copy, pair.To, ignoreCase: true);

        var h = new UndoHistory();
        h.Record(new UndoEntry.Copied(r.Done));
        try
        {
            Assert.Empty((await h.UndoAsync()).NotUndone);
            Assert.False(Directory.Exists(copy));
            Assert.Empty((await h.RedoAsync()).NotUndone);
            Assert.True(File.Exists(Path.Combine(copy, "sub", "b.txt")));
        }
        finally { await RecycleBin.PurgeAsync(copy); }
    }

    // I2: a folder and a file with the same name can't replace each other.
    [Fact]
    public async Task Plan_FolderOntoFile_ReplaceBecomesKeepBoth()
    {
        using var t = new TempTree();
        string x = t.Dir(@"src\X"); t.File(@"src\X\in.txt"); t.File(@"dest\X");
        var resolver = new Always(Resolution.Replace);
        var plan = await ConflictPlanner.PlanAsync(TransferKind.Copy, [x], Path.Combine(t.Root, "dest"), resolver, default);
        Assert.False(Assert.Single(resolver.Asked).CanReplace);
        var op = Assert.Single(plan.Ops);
        Assert.False(op.Overwrite);
        Assert.Equal("X (2)", op.NewName);
    }

    // Promoted minor: two sources with one name never silently overwrite each other.
    [Fact]
    public async Task Plan_ClashWithAnotherSourceInSamePlan_CannotReplace()
    {
        using var t = new TempTree();
        string x1 = t.Dir(@"one\X"); string x2 = t.Dir(@"two\X"); t.Dir("dest");
        var resolver = new Always(Resolution.Replace);
        var plan = await ConflictPlanner.PlanAsync(TransferKind.Copy, [x1, x2], Path.Combine(t.Root, "dest"), resolver, default);
        Assert.False(Assert.Single(resolver.Asked).CanReplace);
        Assert.DoesNotContain(plan.Ops, o => o.Overwrite);
        Assert.Contains(plan.Ops, o => o.NewName == "X (2)");
    }

    // I3: one missing source doesn't stop the rest.
    [Fact]
    public async Task Copy_VanishedSourceInMiddle_OthersStillCopy()
    {
        using var t = new TempTree();
        string a = t.File(@"src\a.txt"), gone = Path.Combine(t.Root, "src", "gone.txt"), c = t.File(@"src\c.txt");
        string dest = t.Dir("dest");
        var ops = new[] { a, gone, c }.Select(s => new PlannedOp(TransferKind.Copy, s, dest, null, false)).ToList();
        var r = await ShellFileOperation.TransferAsync(new TransferPlan(ops, null, []), null, default);
        Assert.True(File.Exists(Path.Combine(dest, "a.txt")));
        Assert.True(File.Exists(Path.Combine(dest, "c.txt")));
        Assert.Equal(gone, Assert.Single(r.Failures).Path, ignoreCase: true);
    }

    // I4: what the cursor promises is what happens, and other apps are never told "move".
    [Fact]
    public void Drop_External_IsCopyUnlessShift_AndReportsCopy()
    {
        var plain = DropRules.ForDrop(ctrl: false, shift: false, external: true, [@"D:\a\x.txt"], @"D:\b");
        Assert.Equal(TransferKind.Copy, plain.Kind);
        Assert.False(plain.ReportMove);
        var shifted = DropRules.ForDrop(ctrl: false, shift: true, external: true, [@"D:\a\x.txt"], @"D:\b");
        Assert.Equal(TransferKind.Move, shifted.Kind);
        Assert.False(shifted.ReportMove); // Binder moves it itself; the source must not also delete
        var inside = DropRules.ForDrop(false, false, external: false, [@"D:\a\x.txt"], @"D:\b");
        Assert.Equal(TransferKind.Move, inside.Kind);
    }

    // I5: a refused undo doesn't arm a redo that would hit a different file.
    [Fact]
    public async Task RefusedUndo_ThenRedo_DoesNothing()
    {
        using var t = new TempTree();
        string a = t.File("a.txt");
        var at = DateTime.UtcNow.AddSeconds(-2);
        try
        {
            await ShellFileOperation.DeleteAsync([a], permanent: false, null, default);
            File.WriteAllText(a, "a new file with the same name");
            var h = new UndoHistory();
            h.Record(new UndoEntry.Recycled([a], at));
            var undo = await h.UndoAsync();
            Assert.Single(undo.NotUndone);
            Assert.False(h.CanRedo);
            Assert.Equal("a new file with the same name", File.ReadAllText(a));
        }
        finally { await RecycleBin.PurgeAsync(a); }
    }

    // I6: shell copy-engine errors read as sentences, not codes or unrelated services.
    [Fact]
    public async Task LockedFile_FailureMessageSaysInUse()
    {
        using var t = new TempTree();
        string a = t.File(@"src\a.txt", 5); string dest = t.Dir("dest");
        OpResult r;
        using (new FileStream(a, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            r = await ShellFileOperation.TransferAsync(new TransferPlan([new PlannedOp(TransferKind.Move, a, dest, null, false)], null, []), null, default);
        string message = Assert.Single(r.Failures).Message;
        Assert.Contains("in use", message, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("0x", message);
    }

    [Fact]
    public void Describe_KnownCopyEngineCodes()
    {
        Assert.Contains("in use", ShellErrors.Describe(unchecked((int)0x80270027)), StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("NapAgent", ShellErrors.Describe(unchecked((int)0x8027000C)));
        Assert.Contains("access", ShellErrors.Describe(unchecked((int)0x80070005)), StringComparison.OrdinalIgnoreCase);
    }
}
