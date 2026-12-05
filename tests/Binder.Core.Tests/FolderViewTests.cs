using Binder.Core.Model;
using Binder.Core.Settings;

namespace Binder.Core.Tests;

public class FolderViewTests
{
    [Fact]
    public void UnknownFolder_UsesTheDefaults()
    {
        var s = new BinderSettings { View = ViewMode.Icons, Sort = new SortSpec(SortColumn.Size, false), GroupBy = GroupBy.Kind };
        var v = s.ViewFor(@"C:\New");
        Assert.Equal(new FolderView(ViewMode.Icons, new SortSpec(SortColumn.Size, false), GroupBy.Kind), v);
    }

    [Fact]
    public void RememberedFolder_KeepsItsOwnView_CaseAndSlashInsensitive()
    {
        var s = new BinderSettings();
        s.RememberView(@"C:\Photos\", new FolderView(ViewMode.Gallery, SortSpec.Default with { Column = SortColumn.Modified }, GroupBy.DateModified));
        Assert.Equal(ViewMode.Gallery, s.ViewFor(@"c:\photos").View);
        Assert.Equal(ViewMode.List, s.ViewFor(@"C:\Other").View);
    }

    [Theory]
    [InlineData(ViewMode.Columns, null, ViewMode.Columns)]               // the reported bug: Columns fell back to List
    [InlineData(ViewMode.Columns, ViewMode.Icons, ViewMode.Columns)]     // browsing in columns stays in columns
    [InlineData(ViewMode.List, null, ViewMode.List)]                     // no view of its own: keep the current one
    [InlineData(ViewMode.Icons, null, ViewMode.Icons)]
    [InlineData(ViewMode.List, ViewMode.Gallery, ViewMode.Gallery)]      // a folder's own view wins otherwise
    public void ArrivalView_KeepsTheWindowsView_UnlessTheFolderHasItsOwn(ViewMode current, ViewMode? own, ViewMode expected) =>
        Assert.Equal(expected, BinderSettings.ArrivalView(current, own));

    [Fact]
    public void HasOwnView_MatchesDriveRootsAndFolders()
    {
        var s = new BinderSettings();
        s.RememberView(@"C:\", new FolderView(ViewMode.Icons, SortSpec.Default, GroupBy.None));
        s.RememberView(@"C:\Photos", new FolderView(ViewMode.Icons, SortSpec.Default, GroupBy.None));
        Assert.True(s.HasOwnView(@"C:\"));
        Assert.True(s.HasOwnView(@"c:\photos\"));
        Assert.False(s.HasOwnView(@"D:\"));
    }

    [Fact]
    public void Memory_IsCapped_DroppingTheLeastRecentlyUsed()
    {
        var s = new BinderSettings();
        for (int i = 0; i < BinderSettings.MaxFolderViews + 10; i++)
            s.RememberView($@"C:\F{i}", new FolderView(ViewMode.Icons, SortSpec.Default, GroupBy.None));
        Assert.Equal(BinderSettings.MaxFolderViews, s.FolderViews.Count);
        Assert.Equal(ViewMode.List, s.ViewFor(@"C:\F0").View);   // oldest forgotten
        Assert.Equal(ViewMode.Icons, s.ViewFor($@"C:\F{BinderSettings.MaxFolderViews + 9}").View);
    }

    [Fact]
    public void FolderViews_RoundTrip()
    {
        using var t = new TempTree();
        string file = t.File("settings.json");
        var s = new BinderSettings();
        s.RememberView(@"D:\Music", new FolderView(ViewMode.Columns, new SortSpec(SortColumn.Kind, true, false), GroupBy.Size));
        s.Save(file);
        var r = BinderSettings.Load(file);
        Assert.Equal(new FolderView(ViewMode.Columns, new SortSpec(SortColumn.Kind, true, false), GroupBy.Size), r.ViewFor(@"D:\Music"));
    }
}
