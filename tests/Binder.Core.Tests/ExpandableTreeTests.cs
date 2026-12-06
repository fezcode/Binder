using Binder.Core.Model;

namespace Binder.Core.Tests;

public class ExpandableTreeTests
{
    private const string Root = @"C:\docs";
    private static readonly DateTime T0 = new(2026, 10, 7, 18, 29, 0);

    private static FileEntry F(string rel, long size = 1, int minutes = 0) =>
        new(Path.Combine(Root, rel), Path.GetFileName(rel), false, size, T0.AddMinutes(minutes), "Plain Text", false);
    private static FileEntry D(string rel) =>
        new(Path.Combine(Root, rel), Path.GetFileName(rel), true, null, T0, "Folder", false);
    private static ReadResult Ok(params FileEntry[] e) => new(e, ReadStatus.Ok);
    private static string[] Names(ExpandableTree t) => t.Rows.Select(r => r.Note == RowNote.None ? r.Entry.Name : "<" + r.Note + ">").ToArray();

    [Fact]
    public void Rows_FolderOnTop_NaturalOrder()
    {
        var t = new ExpandableTree();
        t.SetRoot(Root, [F("file10.txt"), F("file2.txt"), D("B-dir")]);
        Assert.Equal(["B-dir", "file2.txt", "file10.txt"], Names(t));
        Assert.All(t.Rows, r => Assert.Equal(0, r.Depth));
    }

    [Fact]
    public void Expand_ShowsLoadingThenChildren()
    {
        var t = new ExpandableTree();
        t.SetRoot(Root, [D("B-dir"), F("z.txt")]);
        t.Expand(Path.Combine(Root, "B-dir"));
        Assert.Equal(["B-dir", "<Loading>", "z.txt"], Names(t));
        Assert.Equal(1, t.Rows[1].Depth);
        Assert.True(t.Rows[0].IsExpanded);

        t.SetChildren(Path.Combine(Root, "B-dir"), Ok(F(@"B-dir\b.txt"), F(@"B-dir\a.txt")));
        Assert.Equal(["B-dir", "a.txt", "b.txt", "z.txt"], Names(t));
        Assert.Equal(1, t.Rows[1].Depth);
    }

    [Fact]
    public void Expand_AccessDenied_ShowsNoteRow()
    {
        var t = new ExpandableTree();
        t.SetRoot(Root, [D("locked")]);
        t.Expand(Path.Combine(Root, "locked"));
        t.SetChildren(Path.Combine(Root, "locked"), ReadResult.Denied);
        Assert.Equal(["locked", "<AccessDenied>"], Names(t));
    }

    [Fact]
    public void Expand_EmptyFolder_ShowsEmptyNote()
    {
        var t = new ExpandableTree();
        t.SetRoot(Root, [D("empty")]);
        t.Expand(Path.Combine(Root, "empty"));
        t.SetChildren(Path.Combine(Root, "empty"), Ok());
        Assert.Equal(["empty", "<Empty>"], Names(t));
    }

    [Fact]
    public void Collapse_HidesChildren_ReexpandRestoresNestedExpansion()
    {
        var t = new ExpandableTree();
        t.SetRoot(Root, [D("a")]);
        t.Expand(Path.Combine(Root, "a"));
        t.SetChildren(Path.Combine(Root, "a"), Ok(D(@"a\b")));
        t.Expand(Path.Combine(Root, @"a\b"));
        t.SetChildren(Path.Combine(Root, @"a\b"), Ok(F(@"a\b\c.txt")));
        Assert.Equal(["a", "b", "c.txt"], Names(t));

        t.Collapse(Path.Combine(Root, "a"));
        Assert.Equal(["a"], Names(t));
        Assert.DoesNotContain(Path.Combine(Root, @"a\b"), t.ExpandedPaths);

        t.Expand(Path.Combine(Root, "a"));
        Assert.Equal(["a", "b", "c.txt"], Names(t));
        Assert.Equal(2, t.Rows[2].Depth);
    }

    [Fact]
    public void Sort_BySizeDescending_FoldersStillOnTop()
    {
        var t = new ExpandableTree();
        t.SetRoot(Root, [F("small.txt", 10), D("dir"), F("big.txt", 9000), F("mid.txt", 500)]);
        t.Sort(new SortSpec(SortColumn.Size, false));
        Assert.Equal(["dir", "big.txt", "mid.txt", "small.txt"], Names(t));
    }

    [Fact]
    public void Sort_ByModifiedTiesFallBackToName()
    {
        var t = new ExpandableTree();
        t.SetRoot(Root, [F("b.txt", minutes: 5), F("a.txt", minutes: 5), F("c.txt", minutes: 1)]);
        t.Sort(new SortSpec(SortColumn.Modified, true));
        Assert.Equal(["c.txt", "a.txt", "b.txt"], Names(t));
    }

    [Fact]
    public void Sort_AppliesToChildren()
    {
        var t = new ExpandableTree();
        t.SetRoot(Root, [D("a")]);
        t.Expand(Path.Combine(Root, "a"));
        t.SetChildren(Path.Combine(Root, "a"), Ok(F(@"a\x.txt", 1), F(@"a\y.txt", 100)));
        t.Sort(new SortSpec(SortColumn.Size, false));
        Assert.Equal(["a", "y.txt", "x.txt"], Names(t));
    }

    [Fact]
    public void SetRoot_KeepsExpansionForPathsThatStillExist()
    {
        var t = new ExpandableTree();
        t.SetRoot(Root, [D("a"), D("b")]);
        t.Expand(Path.Combine(Root, "a"));
        t.Expand(Path.Combine(Root, "b"));
        t.SetRoot(Root, [D("a"), F("new.txt")]);
        Assert.True(t.Rows[0].IsExpanded);
        Assert.Contains(Path.Combine(Root, "a"), t.ExpandedPaths);
        Assert.DoesNotContain(Path.Combine(Root, "b"), t.ExpandedPaths);
    }

    [Fact]
    public void SetRoot_NewFolderClearsExpansion()
    {
        var t = new ExpandableTree();
        t.SetRoot(Root, [D("a")]);
        t.Expand(Path.Combine(Root, "a"));
        t.SetRoot(@"C:\other", [new FileEntry(@"C:\other\a", "a", true, null, T0, "Folder", false)]);
        Assert.Empty(t.ExpandedPaths);
    }

    [Fact]
    public void RowsChanged_RaisedOnExpand()
    {
        var t = new ExpandableTree();
        t.SetRoot(Root, [D("a")]);
        int raised = 0;
        t.RowsChanged += () => raised++;
        t.Expand(Path.Combine(Root, "a"));
        Assert.Equal(1, raised);
    }

    [Fact]
    public void Sort_WithTheSameSpec_DoesNotRebuild()
    {
        var t = new ExpandableTree();
        t.SetRoot(Root, [F("b.txt"), F("a.txt")]);
        int raised = 0;
        t.RowsChanged += () => raised++;
        t.Sort(SortSpec.Default);
        t.Sort(new SortSpec(SortColumn.Name, true));
        Assert.Equal(0, raised);
        t.Sort(new SortSpec(SortColumn.Name, false));
        Assert.Equal(1, raised);
        Assert.Equal(["b.txt", "a.txt"], Names(t));
    }

    [Fact]
    public void SortedOrder_IsKept_AcrossExpand_AndRedoneForNewEntriesOrSpec()
    {
        var t = new ExpandableTree();
        t.SetRoot(Root, [F("file10.txt"), D("dir"), F("file2.txt")]);
        t.Expand(Path.Combine(Root, "dir"));
        t.SetChildren(Path.Combine(Root, "dir"), Ok(F(@"dir\z.txt"), F(@"dir\a.txt")));
        Assert.Equal(["dir", "a.txt", "z.txt", "file2.txt", "file10.txt"], Names(t));
        t.SetRoot(Root, [F("file10.txt"), D("dir"), F("file2.txt"), F("file1.txt")]); // refreshed: a new list
        Assert.Equal(["dir", "a.txt", "z.txt", "file1.txt", "file2.txt", "file10.txt"], Names(t));
        t.Sort(new SortSpec(SortColumn.Size, false));
        Assert.Equal(["dir", "a.txt", "z.txt", "file1.txt", "file2.txt", "file10.txt"], Names(t)); // equal sizes: names break ties
    }
}
