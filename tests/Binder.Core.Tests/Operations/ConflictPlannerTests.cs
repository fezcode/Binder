using Binder.Core.Operations;

namespace Binder.Core.Tests.Operations;

public class ConflictPlannerTests
{
    /// <summary>Answers clashes from a queue and records what it was asked.</summary>
    private sealed class Scripted(params (Resolution, bool)[] answers) : IClashResolver
    {
        private readonly Queue<(Resolution, bool)> queue = new(answers);
        public List<Clash> Asked { get; } = [];
        public Task<(Resolution Choice, bool ApplyToAll)> ResolveAsync(Clash clash, CancellationToken ct)
        {
            Asked.Add(clash);
            return Task.FromResult(queue.Dequeue());
        }
    }

    private sealed class Cancelling : IClashResolver
    {
        public Task<(Resolution Choice, bool ApplyToAll)> ResolveAsync(Clash clash, CancellationToken ct) =>
            throw new OperationCanceledException();
    }

    private static Task<TransferPlan> Plan(TransferKind kind, string[] sources, string dest, IClashResolver r) =>
        ConflictPlanner.PlanAsync(kind, sources, dest, r, default);

    [Fact]
    public async Task Plan_NoClash_CopiesAsIs()
    {
        using var t = new TempTree();
        string a = t.File(@"src\a.txt"); string dest = t.Dir("dest");
        var plan = await Plan(TransferKind.Copy, [a], dest, new Scripted());
        var op = Assert.Single(plan.Ops);
        Assert.Equal(new PlannedOp(TransferKind.Copy, a, dest, null, false), op);
        Assert.Null(plan.Refusal);
    }

    [Fact]
    public async Task Plan_CopyIntoSameFolder_MakesCopies()
    {
        using var t = new TempTree();
        string a = t.File(@"src\a.txt");
        var r = new Scripted();
        var plan = await Plan(TransferKind.Copy, [a], Path.Combine(t.Root, "src"), r);
        Assert.Equal("a - Copy.txt", Assert.Single(plan.Ops).NewName);
        Assert.Empty(r.Asked);
    }

    [Fact]
    public async Task Plan_MoveIntoSameFolder_IsNoOp()
    {
        using var t = new TempTree();
        string a = t.File(@"src\a.txt");
        var plan = await Plan(TransferKind.Move, [a], Path.Combine(t.Root, "src"), new Scripted());
        Assert.Empty(plan.Ops);
        Assert.Null(plan.Refusal);
    }

    [Fact]
    public async Task Plan_FolderIntoItself_IsRefused()
    {
        using var t = new TempTree();
        string d = t.Dir("D"); string sub = t.Dir(@"D\sub");
        var plan = await Plan(TransferKind.Copy, [d], sub, new Scripted());
        Assert.Contains("into itself", plan.Refusal);
        Assert.Empty(plan.Ops);
        var direct = await Plan(TransferKind.Move, [d], d, new Scripted());
        Assert.Contains("into itself", direct.Refusal);
    }

    [Theory]
    [InlineData(Resolution.Replace)]
    [InlineData(Resolution.Skip)]
    [InlineData(Resolution.KeepBoth)]
    public async Task Plan_FileClash_FollowsResolution(Resolution choice)
    {
        using var t = new TempTree();
        string a = t.File(@"src\a.txt"); t.File(@"dest\a.txt"); string dest = Path.Combine(t.Root, "dest");
        var r = new Scripted((choice, false));
        var plan = await Plan(TransferKind.Copy, [a], dest, r);
        var clash = Assert.Single(r.Asked);
        Assert.Equal(Path.Combine(dest, "a.txt"), clash.Existing);
        Assert.False(clash.BothFolders);
        switch (choice)
        {
            case Resolution.Replace: Assert.True(Assert.Single(plan.Ops).Overwrite); break;
            case Resolution.Skip: Assert.Empty(plan.Ops); break;
            case Resolution.KeepBoth: Assert.Equal("a (2).txt", Assert.Single(plan.Ops).NewName); break;
        }
    }

    [Fact]
    public async Task Plan_ApplyToAll_AsksOnce()
    {
        using var t = new TempTree();
        var sources = new[] { "a.txt", "b.txt", "c.txt" }.Select(n => { t.File($@"dest\{n}"); return t.File($@"src\{n}"); }).ToArray();
        var r = new Scripted((Resolution.Skip, true));
        var plan = await Plan(TransferKind.Copy, sources, Path.Combine(t.Root, "dest"), r);
        Assert.Single(r.Asked);
        Assert.Empty(plan.Ops);
    }

    [Fact]
    public async Task Plan_Merge_RecursesAndAsksInnerClashes()
    {
        using var t = new TempTree();
        t.File(@"dest\X\a.txt");
        string srcX = t.Dir(@"src\X"); t.File(@"src\X\a.txt"); t.File(@"src\X\b.txt");
        string destX = Path.Combine(t.Root, "dest", "X");
        var r = new Scripted((Resolution.Merge, false), (Resolution.Replace, false));
        var plan = await Plan(TransferKind.Copy, [srcX], Path.Combine(t.Root, "dest"), r);
        Assert.True(r.Asked[0].BothFolders);
        Assert.Equal(2, r.Asked.Count);
        Assert.Equal(
            new[] { new PlannedOp(TransferKind.Copy, Path.Combine(srcX, "a.txt"), destX, null, true),
                    new PlannedOp(TransferKind.Copy, Path.Combine(srcX, "b.txt"), destX, null, false) },
            plan.Ops.OrderBy(o => o.Source));
        Assert.Empty(plan.FoldersToRemoveAfterMove);
    }

    [Fact]
    public async Task Plan_MergeMove_RemovesEmptiedSourceFolderAfterwards()
    {
        using var t = new TempTree();
        t.Dir(@"dest\X");
        string srcX = t.Dir(@"src\X"); t.File(@"src\X\b.txt");
        var plan = await Plan(TransferKind.Move, [srcX], Path.Combine(t.Root, "dest"), new Scripted((Resolution.Merge, false)));
        Assert.Equal(srcX, Assert.Single(plan.FoldersToRemoveAfterMove));
    }

    [Fact]
    public async Task Plan_Cancelled_Throws()
    {
        using var t = new TempTree();
        string a = t.File(@"src\a.txt"); t.File(@"dest\a.txt");
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Plan(TransferKind.Copy, [a], Path.Combine(t.Root, "dest"), new Cancelling()));
    }
}
