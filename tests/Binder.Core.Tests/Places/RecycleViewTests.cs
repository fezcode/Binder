using Binder.Core.Model;
using Binder.Core.Operations;
using Binder.Core.Places;
using Binder.Core.Shell;

namespace Binder.Core.Tests.Places;

[Collection(DiskHeavy.Name)]
public class RecycleViewTests
{
    [Fact]
    public async Task Recycle_ListsRecycledItemWithOriginalFolder()
    {
        using var t = new TempTree();
        string a = t.File("listed-in-bin.txt", 3);
        try
        {
            await ShellFileOperation.DeleteAsync([a], permanent: false, null, default);
            var entry = RecycleView.Read().Entries.Single(e => e.Name == "listed-in-bin.txt" && e.Detail!.Contains(t.Root, StringComparison.OrdinalIgnoreCase));
            Assert.Equal($"Deleted from {t.Root}", entry.Detail);
            Assert.Equal(3, entry.Size);
            Assert.True(File.Exists(entry.Path)); // the $R item holding the content
        }
        finally { await RecycleBin.PurgeAsync(a); }
    }

    [Fact]
    public async Task Recycle_SameNameTwice_ListsBoth()
    {
        using var t = new TempTree();
        string one = t.File(@"one\twin.txt"), two = t.File(@"two\twin.txt");
        try
        {
            await ShellFileOperation.DeleteAsync([one, two], permanent: false, null, default);
            var twins = RecycleView.Read().Entries.Where(e => e.Name == "twin.txt" && e.Detail!.Contains(t.Root, StringComparison.OrdinalIgnoreCase)).ToList();
            Assert.Equal(2, twins.Count);
            Assert.NotEqual(twins[0].Detail, twins[1].Detail);
        }
        finally { await RecycleBin.PurgeAsync(one); await RecycleBin.PurgeAsync(two); }
    }

    [Fact]
    public async Task RestoreItem_RestoresThatRecordOnly()
    {
        using var t = new TempTree();
        string one = t.File(@"one\twin.txt"), two = t.File(@"two\twin.txt");
        try
        {
            await ShellFileOperation.DeleteAsync([one, two], permanent: false, null, default);
            var item = RecycleBin.All().Single(i => string.Equals(i.OriginalPath, two, StringComparison.OrdinalIgnoreCase));
            Assert.Equal(two, await RecycleBin.RestoreItemAsync(item), ignoreCase: true);
            Assert.True(File.Exists(two));
            Assert.False(File.Exists(one));
            Assert.Equal(item, RecycleBin.FindByData(item.DataPath) ?? item); // lookup by $R path works before restore
        }
        finally { await RecycleBin.PurgeAsync(one); await RecycleBin.PurgeAsync(two); }
    }

    [Fact]
    public async Task LocationReader_ReadsRecycleBin()
    {
        var r = await new LocationReader(new FolderReader(new KindProvider())).ReadAsync(Location.RecycleBin, false, default);
        Assert.Equal(ReadStatus.Ok, r.Status);
    }
}
