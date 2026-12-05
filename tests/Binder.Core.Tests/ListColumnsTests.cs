using Binder.Core.Model;
using Binder.Core.Settings;
using Binder.Core.Shell;

namespace Binder.Core.Tests;

public class ListColumnsTests
{
    [Fact]
    public async Task FolderReader_ReportsCreationTime()
    {
        using var t = new TempTree();
        string f = t.File("made.txt");
        var created = new DateTime(2020, 5, 17, 9, 30, 0, DateTimeKind.Local);
        File.SetCreationTime(f, created);
        var r = await new FolderReader(new KindProvider()).ReadAsync(t.Root, false, default);
        Assert.Equal(created, r.Entries.Single(e => e.Name == "made.txt").Created);
    }

    [Fact]
    public void Sort_ByCreated_OrdersByCreationTime()
    {
        var older = new FileEntry(@"C:\a", "b-older", false, 1, DateTime.Now, "File", false) { Created = new DateTime(2020, 1, 1) };
        var newer = new FileEntry(@"C:\b", "a-newer", false, 1, DateTime.Now, "File", false) { Created = new DateTime(2024, 1, 1) };
        var spec = new SortSpec(SortColumn.Created, true);
        Assert.True(spec.Compare(older, newer) < 0);
        Assert.True((spec with { Ascending = false }).Compare(older, newer) > 0);
    }

    [Fact]
    public void Settings_DefaultColumns_AreModifiedSizeKind()
    {
        var s = new BinderSettings();
        Assert.Equal([ListColumn.Modified, ListColumn.Size, ListColumn.Kind], s.ListColumns);
        Assert.Equal(ListColumns.All.Count + 1, s.ColumnWidths.Length); // Name plus every optional column
    }

    [Fact]
    public void Settings_OldFourWidths_AreMigrated()
    {
        using var t = new TempTree();
        string file = t.File("settings.json");
        File.WriteAllText(file, """{ "ColumnWidths": [400, 200, 90, 150] }""");
        var s = BinderSettings.Load(file);
        Assert.Equal(400, s.ColumnWidths[0]);
        Assert.Equal(200, s.ColumnWidths[1 + (int)ListColumn.Modified]);
        Assert.Equal(90, s.ColumnWidths[1 + (int)ListColumn.Size]);
        Assert.Equal(150, s.ColumnWidths[1 + (int)ListColumn.Kind]);
        Assert.Equal(ListColumns.All.Count + 1, s.ColumnWidths.Length);
    }

    [Fact]
    public void Settings_SixWidths_GainTheMediaColumns()
    {
        using var t = new TempTree();
        string file = t.File("settings.json");
        File.WriteAllText(file, """{ "ColumnWidths": [400, 200, 180, 90, 150, 80] }""");
        var s = BinderSettings.Load(file);
        Assert.Equal(ListColumns.All.Count + 1, s.ColumnWidths.Length);
        Assert.Equal([400, 200, 180, 90, 150, 80], s.ColumnWidths.Take(6));
        Assert.Contains(ListColumn.Dimensions, ListColumns.All);
        Assert.Equal("Length", ListColumns.Title(ListColumn.Duration));
        Assert.Null(ListColumns.SortsBy(ListColumn.Authors));
    }

    [Fact]
    public void Settings_ListColumns_RoundTrip_InCanonicalOrder()
    {
        using var t = new TempTree();
        string file = t.File("settings.json");
        new BinderSettings { ListColumns = [ListColumn.Tags, ListColumn.Created, ListColumn.Tags] }.Save(file);
        Assert.Equal([ListColumn.Created, ListColumn.Tags], BinderSettings.Load(file).ListColumns);
    }

    [Fact]
    public void Toggle_AddsAndRemoves_KeepingOrder()
    {
        IReadOnlyList<ListColumn> cols = [ListColumn.Modified, ListColumn.Kind];
        cols = ListColumns.Toggle(cols, ListColumn.Size);
        Assert.Equal([ListColumn.Modified, ListColumn.Size, ListColumn.Kind], cols);
        cols = ListColumns.Toggle(cols, ListColumn.Modified);
        Assert.Equal([ListColumn.Size, ListColumn.Kind], cols);
    }
}
