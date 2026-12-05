using Binder.Core.Model;
using Binder.Core.Places;
using Binder.Core.Polish;
using Binder.Core.Shell;
using Binder.Core.Sidebar;

namespace Binder.Core.Tests;

public class SidebarEditTests
{
    private static readonly DriveSpec[] C = [new(@"C:\", "", true, false)];

    [Fact]
    public void Pinned_AppearsAfterTop_InOrder_SkipsMissing()
    {
        using var t = new TempTree();
        string a = t.Dir("Alpha"), b = t.Dir("Beta");
        var s = SidebarModel.Build(C, favorites: null, pinned: [b, Path.Combine(t.Root, "gone"), a]);
        Assert.Equal("Pinned", s[1].Title);
        Assert.Equal(["Beta", "Alpha"], s[1].Items.Select(i => i.Title));
        Assert.All(s[1].Items, i => Assert.Equal(SidebarIcon.Pinned, i.Icon));
        Assert.Equal("Favorites", s[2].Title);
    }

    [Fact]
    public void NoPinned_NoPinnedSection()
    {
        var s = SidebarModel.Build(C, favorites: null);
        Assert.DoesNotContain(s, x => x.Title == "Pinned");
    }

    [Fact]
    public void Tags_SectionIsLast_WithSevenColours()
    {
        var s = SidebarModel.Build(C, favorites: null);
        var tags = s[^1];
        Assert.Equal("Tags", tags.Title);
        Assert.Equal(Enum.GetValues<TagColor>(), tags.Items.Select(i => i.Tag!.Value));
        Assert.Equal(Location.Tag(TagColor.Red), tags.Items[0].Path);
        Assert.Equal("Red", tags.Items[0].Title);
    }

    [Fact]
    public void Hidden_ItemsAreLeftOut_AndEmptySectionsDropped()
    {
        var hidden = new[] { Location.Recents, Location.Shared, Location.Network, Location.Tag(TagColor.Gray) };
        var s = SidebarModel.Build(C, favorites: null, hidden: hidden);
        Assert.DoesNotContain(s, x => x.Title == ""); // Recents and Shared both hidden
        Assert.DoesNotContain(s.SelectMany(x => x.Items), i => hidden.Contains(i.Path));
        Assert.Equal(6, s.Single(x => x.Title == "Tags").Items.Count);
    }

    [Fact]
    public void SavedSearches_AppearBeforeTags()
    {
        string loc = Location.Search(@"C:\Users", "kind:pdf");
        var s = SidebarModel.Build(C, favorites: null, saved: [new SavedSearch("PDFs", loc)]);
        var section = s.Single(x => x.Title == "Saved Searches");
        var item = Assert.Single(section.Items);
        Assert.Equal(("PDFs", loc, SidebarIcon.Search), (item.Title, item.Path, item.Icon));
        Assert.Equal("Tags", s[^1].Title);
        Assert.DoesNotContain(SidebarModel.Build(C, favorites: null), x => x.Title == "Saved Searches");
    }

    [Fact]
    public void Location_Tag_RoundTrips()
    {
        string loc = Location.Tag(TagColor.Purple);
        Assert.Equal(LocationKind.Tag, Location.KindOf(loc));
        Assert.Equal(TagColor.Purple, Location.ParseTag(loc));
        Assert.Equal("Purple", Location.Title(loc));
        Assert.False(Location.IsWritable(loc));
        Assert.Null(Location.ParseTag(@"C:\x"));
    }
}

public class TagIndexTests
{
    [Fact]
    public void Read_ListsItemsThatStillCarryTheTag_AndForgetsTheRest()
    {
        using var t = new TempTree();
        string red = t.File("red.txt"), blue = t.File("blue.txt"), gone = t.File("gone.txt"), untagged = t.File("untagged.txt");
        string redFolder = t.Dir("RedFolder");
        Tags.Write(red, [TagColor.Red]);
        Tags.Write(blue, [TagColor.Blue]);
        Tags.Write(redFolder, [TagColor.Red, TagColor.Green]);
        var index = new TagIndex(Path.Combine(t.Root, "tags.json"));
        foreach (var p in new[] { red, blue, gone, untagged, redFolder }) index.Record(p, [TagColor.Red]);
        File.Delete(gone);

        var result = index.Read(TagColor.Red, new KindProvider());

        Assert.Equal(ReadStatus.Ok, result.Status);
        Assert.Equal(["red.txt", "RedFolder"], result.Entries.Select(e => e.Name).OrderBy(n => n));
        Assert.True(result.Entries.Single(e => e.Name == "RedFolder").IsFolder);
        Assert.Equal($"In {t.Root}", result.Entries.Single(e => e.Name == "red.txt").Detail);
        // The deleted file and the one that turned out untagged are dropped from the index.
        Assert.DoesNotContain(gone, index.Paths, StringComparer.OrdinalIgnoreCase);
        Assert.DoesNotContain(untagged, index.Paths, StringComparer.OrdinalIgnoreCase);
    }

    [Fact]
    public void Record_WithNoTags_Removes_AndPersists()
    {
        using var t = new TempTree();
        string file = Path.Combine(t.Root, "tags.json");
        string a = t.File("a.txt");
        var index = new TagIndex(file);
        index.Record(a, [TagColor.Red]);
        Assert.Contains(a, new TagIndex(file).Paths, StringComparer.OrdinalIgnoreCase);
        index.Record(a, []);
        Assert.Empty(new TagIndex(file).Paths);
    }

    [Fact]
    public void CorruptIndexFile_StartsEmpty()
    {
        using var t = new TempTree();
        string file = t.File("tags.json");
        File.WriteAllText(file, "{nope");
        Assert.Empty(new TagIndex(file).Paths);
    }
}
