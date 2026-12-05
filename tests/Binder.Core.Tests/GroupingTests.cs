using Binder.Core.Model;

namespace Binder.Core.Tests;

public class GroupingTests
{
    private static readonly DateTime Now = new(2026, 12, 5, 14, 30, 0);
    private static readonly Comparison<FileEntry> ByName = (a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);

    private static FileEntry File(string name, long? size = 10, DateTime? modified = null, string kind = "Text Document")
        => new(@"C:\D\" + name, name, false, size, modified ?? Now, kind, false);

    private static FileEntry Folder(string name, DateTime? modified = null)
        => new(@"C:\D\" + name, name, true, null, modified ?? Now, "Folder", false);

    private static string TitleOf(IReadOnlyList<EntryGroup> groups, string name)
        => groups.Single(g => g.Entries.Any(e => e.Name == name)).Title;

    private static void AssertNoneLostOrDuplicated(IEnumerable<FileEntry> input, IReadOnlyList<EntryGroup> groups)
    {
        var flat = groups.SelectMany(g => g.Entries).ToList();
        Assert.Equal(input.Count(), flat.Count);
        Assert.Equal(input.OrderBy(e => e.Path), flat.OrderBy(e => e.Path));
        Assert.DoesNotContain(groups, g => g.Entries.Count == 0);
    }

    [Fact]
    public void None_is_a_single_untitled_group_in_order()
    {
        var input = new[] { File("b"), File("a"), Folder("c") };
        var groups = Grouping.Group(input, GroupBy.None, Now, ByName);
        var g = Assert.Single(groups);
        Assert.Equal("", g.Title);
        Assert.Equal(["a", "b", "c"], g.Entries.Select(e => e.Name));
    }

    [Fact]
    public void None_with_no_entries_gives_no_groups()
        => Assert.Empty(Grouping.Group([], GroupBy.None, Now, ByName));

    [Fact]
    public void Kind_groups_alphabetically_with_folders_first()
    {
        var input = new[]
        {
            File("z.txt", kind: "Text Document"), File("a.png", kind: "PNG File"), Folder("m"),
            File("b.txt", kind: "Text Document"), File("c.zip", kind: "Compressed (zipped) Folder"), Folder("b"),
        };
        var groups = Grouping.Group(input, GroupBy.Kind, Now, ByName);
        Assert.Equal(["Folder", "Compressed (zipped) Folder", "PNG File", "Text Document"], groups.Select(g => g.Title));
        Assert.Equal(["b", "m"], groups[0].Entries.Select(e => e.Name));
        Assert.Equal(["b.txt", "z.txt"], groups[3].Entries.Select(e => e.Name));
        AssertNoneLostOrDuplicated(input, groups);
    }

    [Fact]
    public void DateModified_boundaries()
    {
        DateTime today = Now.Date;
        var input = new[]
        {
            File("future", modified: Now.AddDays(3)),
            File("midnight", modified: today),                       // Today starts at local midnight
            File("justBeforeMidnight", modified: today.AddTicks(-1)), // Yesterday
            File("yesterdayStart", modified: today.AddDays(-1)),      // Yesterday
            File("twoDays", modified: today.AddDays(-1).AddTicks(-1)), // Previous 7 Days
            File("sevenDays", modified: today.AddDays(-7)),           // Previous 7 Days (whole calendar day 7 ago)
            File("eightDays", modified: today.AddDays(-7).AddTicks(-1)), // Previous 30 Days
            File("thirtyDays", modified: today.AddDays(-30)),         // Previous 30 Days
            File("thirtyOneDays", modified: today.AddDays(-30).AddTicks(-1)), // month: November
            File("march", modified: new DateTime(2026, 3, 9)),
            File("jan1", modified: new DateTime(2026, 1, 1)),
            File("lastYear", modified: new DateTime(2025, 12, 31, 23, 59, 59)),
            File("old", modified: new DateTime(2019, 6, 1)),
        };
        var groups = Grouping.Group(input, GroupBy.DateModified, Now, ByName);

        Assert.Equal("Today", TitleOf(groups, "future"));
        Assert.Equal("Today", TitleOf(groups, "midnight"));
        Assert.Equal("Yesterday", TitleOf(groups, "justBeforeMidnight"));
        Assert.Equal("Yesterday", TitleOf(groups, "yesterdayStart"));
        Assert.Equal("Previous 7 Days", TitleOf(groups, "twoDays"));
        Assert.Equal("Previous 7 Days", TitleOf(groups, "sevenDays"));
        Assert.Equal("Previous 30 Days", TitleOf(groups, "eightDays"));
        Assert.Equal("Previous 30 Days", TitleOf(groups, "thirtyDays"));
        Assert.Equal("November", TitleOf(groups, "thirtyOneDays"));
        Assert.Equal("March", TitleOf(groups, "march"));
        Assert.Equal("January", TitleOf(groups, "jan1"));
        Assert.Equal("2025", TitleOf(groups, "lastYear"));
        Assert.Equal("2019", TitleOf(groups, "old"));

        Assert.Equal(["Today", "Yesterday", "Previous 7 Days", "Previous 30 Days", "November", "March", "January", "2025", "2019"],
            groups.Select(g => g.Title));
        AssertNoneLostOrDuplicated(input, groups);
    }

    [Fact]
    public void DateModified_early_in_the_year_spills_into_last_year()
    {
        var now = new DateTime(2027, 1, 3, 9, 0, 0);
        var input = new[] { File("a", modified: new DateTime(2026, 12, 30)), File("b", modified: new DateTime(2026, 11, 1)) };
        var groups = Grouping.Group(input, GroupBy.DateModified, now, ByName);
        Assert.Equal(["Previous 7 Days", "2026"], groups.Select(g => g.Title));
    }

    [Fact]
    public void DateModified_keeps_order_inside_groups()
    {
        var input = new[] { File("c"), File("a"), File("b") };
        var groups = Grouping.Group(input, GroupBy.DateModified, Now, ByName);
        Assert.Equal(["a", "b", "c"], Assert.Single(groups).Entries.Select(e => e.Name));
    }

    [Fact]
    public void Size_boundaries_fall_on_the_lower_edge_of_the_larger_group()
    {
        const long KB = 1024, MB = 1024 * KB, GB = 1024 * MB;
        var input = new[]
        {
            Folder("dir"),
            File("zero", 0), File("unknown", null),
            File("one", 1), File("tinyMax", 16 * KB - 1),
            File("smallMin", 16 * KB), File("smallMax", MB - 1),
            File("mediumMin", MB), File("mediumMax", 128 * MB - 1),
            File("largeMin", 128 * MB), File("largeMax", GB - 1),
            File("hugeMin", GB), File("enormous", 50 * GB),
        };
        var groups = Grouping.Group(input, GroupBy.Size, Now, ByName);

        Assert.Equal("Folders", TitleOf(groups, "dir"));
        Assert.Equal("Empty", TitleOf(groups, "zero"));
        Assert.Equal("Empty", TitleOf(groups, "unknown"));
        Assert.Equal("Tiny (under 16 KB)", TitleOf(groups, "one"));
        Assert.Equal("Tiny (under 16 KB)", TitleOf(groups, "tinyMax"));
        Assert.Equal("Small (16 KB – 1 MB)", TitleOf(groups, "smallMin"));
        Assert.Equal("Small (16 KB – 1 MB)", TitleOf(groups, "smallMax"));
        Assert.Equal("Medium (1 – 128 MB)", TitleOf(groups, "mediumMin"));
        Assert.Equal("Medium (1 – 128 MB)", TitleOf(groups, "mediumMax"));
        Assert.Equal("Large (128 MB – 1 GB)", TitleOf(groups, "largeMin"));
        Assert.Equal("Large (128 MB – 1 GB)", TitleOf(groups, "largeMax"));
        Assert.Equal("Huge (over 1 GB)", TitleOf(groups, "hugeMin"));
        Assert.Equal("Huge (over 1 GB)", TitleOf(groups, "enormous"));

        Assert.Equal(["Folders", "Empty", "Tiny (under 16 KB)", "Small (16 KB – 1 MB)", "Medium (1 – 128 MB)",
            "Large (128 MB – 1 GB)", "Huge (over 1 GB)"], groups.Select(g => g.Title));
        AssertNoneLostOrDuplicated(input, groups);
    }

    [Fact]
    public void Size_leaves_out_empty_groups()
    {
        var input = new[] { File("b", 5), File("a", 2L * 1024 * 1024 * 1024) };
        var groups = Grouping.Group(input, GroupBy.Size, Now, ByName);
        Assert.Equal(["Tiny (under 16 KB)", "Huge (over 1 GB)"], groups.Select(g => g.Title));
    }
}
