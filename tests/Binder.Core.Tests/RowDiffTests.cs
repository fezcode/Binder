using Binder.Core.Model;

namespace Binder.Core.Tests;

public class RowDiffTests
{
    /// <summary>Applies a plan to a copy of old the way the UI does: removes (descending), then inserts (ascending).</summary>
    private static List<string> Apply(IReadOnlyList<string> old, IReadOnlyList<string> @new, RowDiff.Plan plan)
    {
        if (plan.Reset) return [.. @new];
        var list = old.ToList();
        foreach (int i in plan.RemoveAt) list.RemoveAt(i);
        foreach (int i in plan.InsertAt) list.Insert(i, @new[i]);
        return list;
    }

    [Fact]
    public void Expand_IsPureInsert()
    {
        string[] old = ["a", "b", "c"], @new = ["a", "a/1", "a/2", "b", "c"];
        var plan = RowDiff.Compute(old, @new);
        Assert.False(plan.Reset);
        Assert.Empty(plan.RemoveAt);
        Assert.Equal([1, 2], plan.InsertAt);
        Assert.Equal(@new, Apply(old, @new, plan));
    }

    [Fact]
    public void Collapse_IsPureRemoveDescending()
    {
        string[] old = ["a", "a/1", "a/2", "b"], @new = ["a", "b"];
        var plan = RowDiff.Compute(old, @new);
        Assert.False(plan.Reset);
        Assert.Equal([2, 1], plan.RemoveAt);
        Assert.Equal(@new, Apply(old, @new, plan));
    }

    [Fact]
    public void Refresh_MixedInsertAndRemove()
    {
        string[] old = ["a", "b", "c", "d"], @new = ["a", "b2", "c", "e", "f"];
        var plan = RowDiff.Compute(old, @new);
        Assert.False(plan.Reset);
        Assert.Equal(@new, Apply(old, @new, plan));
    }

    [Fact]
    public void SmallReorder_IsInPlaceAndCorrect()
    {
        string[] old = ["a", "b", "c"], @new = ["c", "b", "a"];
        var plan = RowDiff.Compute(old, @new);
        Assert.False(plan.Reset);
        Assert.Equal(@new, Apply(old, @new, plan));
    }

    [Fact]
    public void FullResort_OfLargeList_IsReset()
    {
        var old = Enumerable.Range(0, 3000).Select(i => "k" + i).ToList();
        var @new = old.AsEnumerable().Reverse().ToList();
        Assert.True(RowDiff.Compute(old, @new).Reset);
    }

    [Fact]
    public void Identical_IsNoOp()
    {
        var plan = RowDiff.Compute(["a", "b"], ["a", "b"]);
        Assert.False(plan.Reset);
        Assert.Empty(plan.RemoveAt);
        Assert.Empty(plan.InsertAt);
    }

    [Fact]
    public void FromEmpty_IsReset() => Assert.True(RowDiff.Compute([], ["a", "b"]).Reset);

    [Fact]
    public void HugeChange_IsReset()
    {
        var old = Enumerable.Range(0, 2000).Select(i => "o" + i).ToList();
        var @new = Enumerable.Range(0, 2000).Select(i => "n" + i).ToList();
        Assert.True(RowDiff.Compute(old, @new).Reset);
    }
}
