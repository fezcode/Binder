using Binder.Core.Model;

namespace Binder.Core.Tests;

public class TreeGroupingTests
{
    private static FileEntry F(string name, string kind, bool folder = false) =>
        new(@"C:\x\" + name, name, folder, folder ? null : 10, DateTime.Now, kind, false);

    [Fact]
    public void GroupByKind_AddsHeaderRows_BeforeEachGroup()
    {
        var tree = new ExpandableTree();
        tree.SetRoot(@"C:\x", [F("b.txt", "Text"), F("a.png", "PNG File"), F("Docs", "Folder", true), F("c.txt", "Text")]);
        tree.SetGroup(GroupBy.Kind);

        var rows = tree.Rows;
        Assert.Equal(["Folder", "Docs", "PNG File", "a.png", "Text", "b.txt", "c.txt"], rows.Select(r => r.Entry.Name));
        Assert.Equal(RowNote.Group, rows[0].Note);
        Assert.Equal(RowNote.None, rows[1].Note);
        Assert.Equal(3, rows.Count(r => r.Note == RowNote.Group));
        Assert.Equal(rows.Count, rows.Select(r => r.Key).Distinct().Count()); // header keys never clash with items
    }

    [Fact]
    public void ExpandedFolder_StaysUnderItsGroup()
    {
        var tree = new ExpandableTree();
        var docs = F("Docs", "Folder", true);
        tree.SetRoot(@"C:\x", [docs, F("a.txt", "Text")]);
        tree.SetGroup(GroupBy.Kind);
        tree.Expand(docs.Path);
        tree.SetChildren(docs.Path, new ReadResult([new FileEntry(@"C:\x\Docs\in.txt", "in.txt", false, 1, DateTime.Now, "Text", false)], ReadStatus.Ok));

        Assert.Equal(["Folder", "Docs", "in.txt", "Text", "a.txt"], tree.Rows.Select(r => r.Entry.Name));
        Assert.Equal(1, tree.Rows[2].Depth);
    }

    [Fact]
    public void GroupNone_HasNoHeaders()
    {
        var tree = new ExpandableTree();
        tree.SetRoot(@"C:\x", [F("b.txt", "Text"), F("a.png", "PNG File")]);
        tree.SetGroup(GroupBy.Kind);
        tree.SetGroup(GroupBy.None);
        Assert.DoesNotContain(tree.Rows, r => r.Note == RowNote.Group);
    }
}
