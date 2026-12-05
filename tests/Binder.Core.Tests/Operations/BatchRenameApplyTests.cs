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
