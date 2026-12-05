using Binder.Core.Model;
using Binder.Core.Settings;
using Binder.Core.Shell;
using Binder.Core.Sidebar;
using Binder.Core.Watching;

namespace Binder.Core.Tests;

public class SidebarTests
{
    [Fact]
    public void Sidebar_HasTopFavoritesAndLocations()
    {
        var s = SidebarModel.Build([new DriveSpec(@"C:\", "", true, false), new DriveSpec(@"E:\", "USB STICK", true, true)], favorites: null);
        Assert.Equal("", s[0].Title); // untitled top section, as in Finder
        Assert.Equal(["Recents", "Shared"], s[0].Items.Select(i => i.Title));
        Assert.Equal(Binder.Core.Places.Location.Recents, s[0].Items[0].Path);
        Assert.Equal("Favorites", s[1].Title);
        Assert.Equal(["Applications", "Desktop", "Documents", "Downloads"], s[1].Items.Select(i => i.Title));
        Assert.Equal(KnownFolders.Downloads, s[1].Items[3].Path);
        Assert.Equal("Locations", s[2].Title);
        var locations = s[2].Items;
        Assert.Contains(locations, i => i.Title == Environment.UserName && i.Icon == SidebarIcon.Home);
        Assert.Contains(locations, i => i.Title == "This PC" && i.Path == Binder.Core.Places.Location.ThisPc);
        var c = locations.Single(i => i.Path == @"C:\");
        Assert.Equal("Local Disk (C:)", c.Title);
        Assert.Equal(SidebarIcon.Drive, c.Icon);
        var e = locations.Single(i => i.Path == @"E:\");
        Assert.Equal("USB STICK (E:)", e.Title);
        Assert.Equal(SidebarIcon.RemovableDrive, e.Icon);
        Assert.Equal(["Network", "Recycle Bin"], locations.TakeLast(2).Select(i => i.Title));
    }

    [Fact]
    public void Sidebar_CustomFavorites_InOrder_SkipsMissing()
    {
        using var t = new TempTree();
        string a = t.Dir("Alpha"), b = t.Dir("Beta");
        var s = SidebarModel.Build([new DriveSpec(@"C:\", "", true, false)], favorites: [b, Path.Combine(t.Root, "gone"), a]);
        Assert.Equal(["Beta", "Alpha"], s[1].Items.Select(i => i.Title));
        Assert.All(s[1].Items, i => Assert.Equal(SidebarIcon.Folder, i.Icon));
    }

    [Fact]
    public void Sidebar_KnownFolderFavoritesKeepTheirIcons()
    {
        var s = SidebarModel.Build(Array.Empty<DriveSpec>(), favorites: [KnownFolders.Downloads]);
        Assert.Equal(SidebarIcon.Downloads, Assert.Single(s[1].Items).Icon);
    }

    [Fact]
    public void Sidebar_DefaultFavorites_AreTheFourKnownFolders() =>
        Assert.Equal([KnownFolders.Programs, KnownFolders.Desktop, KnownFolders.Documents, KnownFolders.Downloads], SidebarModel.DefaultFavorites);

    [Fact]
    public void Sidebar_SkipsNotReadyDrives()
    {
        var s = SidebarModel.Build([new DriveSpec(@"C:\", "OS", true, false), new DriveSpec(@"F:\", null, false, true)], favorites: null);
        Assert.DoesNotContain(s[2].Items, i => i.Path == @"F:\");
    }

    [Fact]
    public void Sidebar_RealDrivesIncludeSystemDrive()
    {
        var s = SidebarModel.Build(DriveInfo.GetDrives(), favorites: null);
        string sys = Path.GetPathRoot(Environment.SystemDirectory)!;
        Assert.Contains(s[2].Items, i => string.Equals(i.Path, sys, StringComparison.OrdinalIgnoreCase));
    }
}

public class SettingsTests
{
    [Fact]
    public void Settings_RoundTrip()
    {
        using var t = new TempTree();
        string file = Path.Combine(t.Root, "sub", "settings.json");
        var s = new BinderSettings
        {
            WindowButtons = WindowButtonsPosition.Right,
            Accent = "#00FF00",
            ShowHidden = true,
            Sort = new SortSpec(SortColumn.Size, false),
            ColumnWidths = [1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15],
            LastFolder = @"C:\x",
            WindowBounds = [10, 20, 800, 600],
        };
        s.Save(file);
        var r = BinderSettings.Load(file);
        Assert.Equal(WindowButtonsPosition.Right, r.WindowButtons);
        Assert.Equal("#00FF00", r.Accent);
        Assert.True(r.ShowHidden);
        Assert.Equal(new SortSpec(SortColumn.Size, false), r.Sort);
        Assert.Equal([1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15], r.ColumnWidths);
        Assert.Equal(@"C:\x", r.LastFolder);
        Assert.Equal([10, 20, 800, 600], r.WindowBounds!);
    }

    [Fact]
    public void Settings_ColumnViewWidth_RoundTripsAndIsClamped()
    {
        using var t = new TempTree();
        string file = t.File("settings.json");
        Assert.Equal(240, new BinderSettings().ColumnViewWidth);
        new BinderSettings { ColumnViewWidth = 333 }.Save(file);
        Assert.Equal(333, BinderSettings.Load(file).ColumnViewWidth);
        new BinderSettings { ColumnViewWidth = 5 }.Save(file); // a hand-edited or corrupt value
        Assert.Equal(BinderSettings.MinColumnViewWidth, BinderSettings.Load(file).ColumnViewWidth);
        new BinderSettings { ColumnViewWidth = 99999 }.Save(file);
        Assert.Equal(BinderSettings.MaxColumnViewWidth, BinderSettings.Load(file).ColumnViewWidth);
    }

    [Fact]
    public void Settings_Defaults()
    {
        var d = new BinderSettings();
        Assert.Equal(WindowButtonsPosition.Left, d.WindowButtons);
        Assert.Equal("#B8327A", d.Accent);
        Assert.False(d.ShowHidden);
        Assert.Equal(SortSpec.Default, d.Sort);
    }

    [Fact]
    public void Settings_CorruptFile_ReturnsDefaults()
    {
        using var t = new TempTree();
        string file = t.File("settings.json");
        File.WriteAllText(file, "{not json");
        Assert.Equal(WindowButtonsPosition.Left, BinderSettings.Load(file).WindowButtons);
    }

    [Fact]
    public void Settings_MissingFile_ReturnsDefaults()
    {
        using var t = new TempTree();
        Assert.Equal("#B8327A", BinderSettings.Load(Path.Combine(t.Root, "none.json")).Accent);
    }
}

[Collection(DiskHeavy.Name)]
public class WatcherTests
{
    private static async Task<int> CountAsync(Func<Task> act, FolderWatcher w, int waitMs = 1000)
    {
        int raised = 0;
        w.Changed += () => Interlocked.Increment(ref raised);
        await act();
        await Task.Delay(waitMs);
        return raised;
    }

    [Fact]
    public async Task Watcher_CoalescesBurst()
    {
        using var t = new TempTree();
        using var w = new FolderWatcher(TimeSpan.FromMilliseconds(150));
        w.Watch([t.Root]);
        int n = await CountAsync(async () =>
        {
            for (int i = 0; i < 20; i++) { t.File($"f{i}.txt"); await Task.Delay(2); }
        }, w);
        Assert.Equal(1, n);
    }

    [Fact]
    public async Task Watcher_WatchedFolderDeleted_RaisesChanged()
    {
        using var t = new TempTree();
        string a = t.Dir("a");
        using var w = new FolderWatcher(TimeSpan.FromMilliseconds(150));
        w.Watch([a]);
        int n = await CountAsync(() => { Directory.Delete(a); return Task.CompletedTask; }, w);
        Assert.True(n >= 1);
    }

    [Fact]
    public async Task Watcher_WatchReplacesSet()
    {
        using var t = new TempTree();
        string a = t.Dir("a"), b = t.Dir("b");
        using var w = new FolderWatcher(TimeSpan.FromMilliseconds(100));
        w.Watch([a]);
        w.Watch([b]);
        int n = await CountAsync(() => { t.File(@"a\x.txt"); return Task.CompletedTask; }, w, 500);
        Assert.Equal(0, n);
    }
}
