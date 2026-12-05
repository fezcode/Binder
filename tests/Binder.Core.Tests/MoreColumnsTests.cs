using Binder.Core.Formatting;
using Binder.Core.Model;
using Binder.Core.Settings;
using Binder.Core.Shell;

namespace Binder.Core.Tests;

public class MoreColumnsTests
{
    [Fact]
    public async Task FolderReader_ReportsAccessTimeAndAttributes()
    {
        using var t = new TempTree();
        string f = t.File("a.txt");
        var accessed = new DateTime(2021, 3, 4, 5, 6, 7, DateTimeKind.Local);
        File.SetLastAccessTime(f, accessed);
        File.SetAttributes(f, FileAttributes.ReadOnly | FileAttributes.Archive);
        try
        {
            var e = (await new FolderReader(new KindProvider()).ReadAsync(t.Root, false, default)).Entries.Single();
            Assert.Equal(accessed, e.Accessed);
            Assert.True(e.Attributes.HasFlag(FileAttributes.ReadOnly));
        }
        finally { File.SetAttributes(f, FileAttributes.Normal); }
    }

    [Theory]
    [InlineData(FileAttributes.ReadOnly | FileAttributes.Archive, "RA")]
    [InlineData(FileAttributes.Hidden | FileAttributes.System, "HS")]
    [InlineData(FileAttributes.Compressed | FileAttributes.Encrypted, "CE")]
    [InlineData(FileAttributes.Normal, "")]
    [InlineData(FileAttributes.Directory, "")]
    public void Attributes_AreShownAsExplorerLetters(FileAttributes a, string expected) =>
        Assert.Equal(expected, AttributeText.Short(a));

    [Fact]
    public void Owner_OfANewFile_IsTheCurrentUser()
    {
        using var t = new TempTree();
        string f = t.File("mine.txt");
        string? owner = FileOwner.Of(f);
        Assert.NotNull(owner);
        Assert.EndsWith(Environment.UserName, owner, StringComparison.OrdinalIgnoreCase);
        Assert.Null(FileOwner.Of(@"Q:\nope\gone.txt"));
    }

    [Fact]
    public void Sort_ByExtension_ThenName()
    {
        var spec = new SortSpec(SortColumn.Extension, true);
        FileEntry F(string n) => new(@"C:\x\" + n, n, false, 1, DateTime.Now, "File", false);
        Assert.True(spec.Compare(F("b.doc"), F("a.txt")) < 0);
        Assert.True(spec.Compare(F("a.txt"), F("b.txt")) < 0);
    }

    [Fact]
    public void NewColumns_AreListed_AndOldWidthsMigrate()
    {
        foreach (var c in new[] { ListColumn.Accessed, ListColumn.Extension, ListColumn.Where, ListColumn.Attributes, ListColumn.Comments, ListColumn.Owner })
            Assert.Contains(c, ListColumns.All);
        Assert.Equal("Date Accessed", ListColumns.Title(ListColumn.Accessed));
        Assert.Equal(SortColumn.Accessed, ListColumns.SortsBy(ListColumn.Accessed));
        Assert.Equal(SortColumn.Extension, ListColumns.SortsBy(ListColumn.Extension));
        Assert.Null(ListColumns.SortsBy(ListColumn.Owner));

        using var t = new TempTree();
        string file = t.File("settings.json");
        File.WriteAllText(file, """{ "ColumnWidths": [400, 200, 180, 90, 150, 80, 120, 90, 160] }""");
        var s = BinderSettings.Load(file);
        Assert.Equal(ListColumns.All.Count + 1, s.ColumnWidths.Length);
        Assert.Equal([400, 200, 180, 90, 150, 80, 120, 90, 160], s.ColumnWidths.Take(9));
    }
}
