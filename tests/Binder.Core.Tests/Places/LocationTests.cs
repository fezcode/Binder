using Binder.Core.Model;
using Binder.Core.Places;
using Binder.Core.Shell;

namespace Binder.Core.Tests.Places;

public class LocationTests
{
    [Theory]
    [InlineData(@"C:\a", LocationKind.Folder)]
    [InlineData(@"\\server\share", LocationKind.Folder)]
    [InlineData(@"\\server\share\x", LocationKind.Folder)]
    [InlineData(@"\\server", LocationKind.Server)]
    [InlineData("binder:thispc", LocationKind.ThisPc)]
    [InlineData("binder:recycle", LocationKind.Recycle)]
    [InlineData("binder:network", LocationKind.Network)]
    [InlineData("binder:recents", LocationKind.Recents)]
    [InlineData("binder:shared", LocationKind.Shared)]
    public void KindOf_Basic(string location, LocationKind expected) => Assert.Equal(expected, Location.KindOf(location));

    [Fact]
    public void KindOf_ZipFileAndInside()
    {
        using var t = new TempTree();
        string zip = t.File("b.zip");
        Assert.Equal(LocationKind.Zip, Location.KindOf(zip));
        Assert.Equal(LocationKind.Zip, Location.KindOf(Path.Combine(zip, "in", "x")));
        Assert.Equal(LocationKind.Folder, Location.KindOf(t.Root));
    }

    [Fact]
    public void SplitZip_SeparatesArchiveAndInnerPath()
    {
        using var t = new TempTree();
        string zip = t.File("b.zip");
        Assert.Equal((zip, "in/x"), Location.SplitZip(Path.Combine(zip, "in", "x")));
        Assert.Equal((zip, ""), Location.SplitZip(zip));
        Assert.Null(Location.SplitZip(t.Root));
    }

    [Fact]
    public void Search_RoundTrips()
    {
        string s = Location.Search(@"C:\My Docs", "a & b");
        Assert.Equal(LocationKind.Search, Location.KindOf(s));
        Assert.Equal((@"C:\My Docs", "a & b"), Location.ParseSearch(s));
        Assert.Equal("Search “a & b”", Location.Title(s));
    }

    [Fact]
    public void Titles_And_Writability()
    {
        Assert.Equal("Recycle Bin", Location.Title(Location.RecycleBin));
        Assert.Equal("This PC", Location.Title(Location.ThisPc));
        Assert.True(Location.IsWritable(@"C:\a"));
        Assert.False(Location.IsWritable(Location.RecycleBin));
        Assert.True(Location.IsVirtual(Location.Recents));
        Assert.False(Location.IsVirtual(@"C:\a"));
    }

    [Fact]
    public async Task ThisPc_ListsSystemDrive()
    {
        var reader = new LocationReader(new FolderReader(new KindProvider()));
        var r = await reader.ReadAsync(Location.ThisPc, false, default);
        string sys = Path.GetPathRoot(Environment.SystemDirectory)!;
        var drive = r.Entries.Single(e => string.Equals(e.Path, sys, StringComparison.OrdinalIgnoreCase));
        Assert.True(drive.IsFolder);
        Assert.Contains("(" + sys.TrimEnd('\\') + ")", drive.Name);
    }

    [Fact]
    public async Task Folder_DelegatesToFolderReader()
    {
        using var t = new TempTree();
        t.File("x.txt");
        var r = await new LocationReader(new FolderReader(new KindProvider())).ReadAsync(t.Root, false, default);
        Assert.Equal("x.txt", Assert.Single(r.Entries).Name);
    }
}
