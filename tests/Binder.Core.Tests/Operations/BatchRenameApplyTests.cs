using Binder.Core.Operations;

namespace Binder.Core.Tests.Operations;

[Collection(DiskHeavy.Name)]
public class BatchRenameApplyTests
{
    [Fact]
    public async Task Swap_WorksThroughTemporaryNames_AndUndoesInOneStep()
    {
        using var t = new TempTree();
        string a = t.File("a.txt"), b = t.File("b.txt");
        File.WriteAllText(a, "A"); File.WriteAllText(b, "B");
        var plan = new[] { new RenamePlanItem(a, "a.txt", "b.txt", null), new RenamePlanItem(b, "b.txt", "a.txt", null) };

        var result = await BatchRename.ApplyAsync(plan);

        Assert.Empty(result.Failures);
        Assert.Equal("A", File.ReadAllText(b));
        Assert.Equal("B", File.ReadAllText(a));
        Assert.Equal(2, result.Renamed.Count);

        var h = new UndoHistory();
        h.Record(result.Undo!);
        var undone = await h.UndoAsync();
        Assert.Empty(undone.NotUndone);
        Assert.Equal("A", File.ReadAllText(a));
        Assert.Equal("B", File.ReadAllText(b));
        Assert.Equal(2, Directory.GetFiles(t.Root).Length); // no temporary names left behind
    }

    [Fact]
    public async Task Undo_WithOneItemGone_RestoresTheRest_AndLeavesNoTemporaryNames()
    {
        using var t = new TempTree();
        string a = t.File("a.txt"), b = t.File("b.txt"), c = t.File("c.txt");
        var plan = BatchRename.Plan([a, b, c], new AddText("x", AtEnd: true), Path.Exists, Directory.Exists);
        var result = await BatchRename.ApplyAsync(plan);
        Assert.Equal(3, result.Renamed.Count);
        File.Delete(Path.Combine(t.Root, "bx.txt")); // someone removed one of the renamed files

        var h = new UndoHistory();
        h.Record(result.Undo!);
        var undone = await h.UndoAsync();

        Assert.Single(undone.NotUndone);
        Assert.True(File.Exists(a) && File.Exists(c));                       // the others went back
        Assert.DoesNotContain(Directory.GetFiles(t.Root), f => Path.GetFileName(f).StartsWith("~binder-"));
        Assert.True(h.CanRedo);                                              // what was undone can be redone
    }

    [Fact]
    public async Task FolderAndItemsInsideIt_AreAllRenamed_AndUndone()
    {
        using var t = new TempTree();
        string folder = t.Dir("A");
        string inner = t.File(@"A\x.txt");
        var plan = BatchRename.Plan([folder, inner], new AddText("1", AtEnd: true), Path.Exists, Directory.Exists);

        var result = await BatchRename.ApplyAsync(plan);

        Assert.Empty(result.Failures);
        Assert.True(File.Exists(Path.Combine(t.Root, "A1", "x1.txt")));
        Assert.Contains((inner, Path.Combine(t.Root, "A1", "x1.txt")), result.Renamed);

        var h = new UndoHistory();
        h.Record(result.Undo!);
        Assert.Empty((await h.UndoAsync()).NotUndone);
        Assert.True(File.Exists(inner));
    }

    [Fact]
    public async Task Journal_PutsBackItemsLeftAtTemporaryNames()
    {
        using var t = new TempTree();
        string journal = Path.Combine(t.Root, "rename-journal.json");
        string original = Path.Combine(t.Root, "report.txt");
        string temp = t.File("~binder-1234abcd-0");               // a crash left it here
        RenameJournal.Write(journal, [(original, temp, "report-final.txt")]);

        int fixedCount = RenameJournal.Recover(journal);

        Assert.Equal(1, fixedCount);
        Assert.True(File.Exists(original));                         // back under its old name
        Assert.False(File.Exists(temp));
        Assert.False(File.Exists(journal));                         // nothing left to do
    }

    [Fact]
    public void Journal_PutsBackAFolderAndAnItemInsideIt_InAnyOrder()
    {
        using var t = new TempTree();
        string journal = Path.Combine(t.Root, "rename-journal.json");
        // A crash after both were parked: the item's recorded temporary path is under the folder's old name.
        string folderTemp = t.Dir("~binder-1234abcd-0");
        t.File(@"~binder-1234abcd-0\~binder-1234abcd-1");
        string folder = Path.Combine(t.Root, "A"), inner = Path.Combine(folder, "x.txt");
        RenameJournal.Write(journal,
        [
            (inner, Path.Combine(folder, "~binder-1234abcd-1"), "x1.txt"),   // listed first, but needs its folder back
            (folder, folderTemp, "A1"),
        ]);

        Assert.Equal(2, RenameJournal.Recover(journal));
        Assert.True(File.Exists(inner));
    }

    [Fact]
    public async Task ItemsWithProblems_AndUnchanged_AreSkipped()
    {
        using var t = new TempTree();
        string a = t.File("a.txt"), b = t.File("b.txt"), c = t.File("c.txt");
        var plan = new[]
        {
            new RenamePlanItem(a, "a.txt", "x.txt", null),
            new RenamePlanItem(b, "b.txt", "b.txt", "That name is already taken."),
            new RenamePlanItem(c, "c.txt", "c.txt", null),
        };
        var result = await BatchRename.ApplyAsync(plan);
        Assert.Single(result.Renamed);
        Assert.True(File.Exists(Path.Combine(t.Root, "x.txt")));
        Assert.True(File.Exists(b) && File.Exists(c));
    }
}
