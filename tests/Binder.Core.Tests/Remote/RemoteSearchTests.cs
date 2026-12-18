using Binder.Core.Places;
using Binder.Core.Remote;
using Binder.Core.Shell;

namespace Binder.Core.Tests.Remote;

public class RemoteSearchTests
{
    private sealed class Kinds : IKindProvider { public string KindOf(string name, bool isFolder) => isFolder ? "Folder" : "File"; }
    private static readonly RemoteLocation Root = RemoteLocation.Parse("sftp://me@h/srv")!;

    private static async Task<List<string>> Find(FakeRemoteFs fs, string query, bool hidden = false, int maxFolders = 1000)
    {
        var hits = new List<string>();
        await foreach (var batch in RemoteSearch.RunAsync(fs, Root, SearchQuery.Parse(query, DateTime.Now), hidden, new Kinds(), maxFolders, default))
            hits.AddRange(batch.Hits.Select(h => h.Path));
        return hits;
    }

    [Fact]
    public async Task FindsNamesInNestedFolders_AnyCase()
    {
        var fs = new FakeRemoteFs().File("/srv/Report.pdf", 1).File("/srv/a/b/old report.txt", 1).File("/srv/a/other.txt", 1).Folder("/srv/reports");
        var hits = await Find(fs, "report");
        Assert.Equal(["sftp://me@h/srv/Report.pdf", "sftp://me@h/srv/a/b/old report.txt", "sftp://me@h/srv/reports"], hits.Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task Filters_Apply()
    {
        var fs = new FakeRemoteFs().File("/srv/a.pdf", 10).File("/srv/b.txt", 10).Folder("/srv/c");
        Assert.Equal(["sftp://me@h/srv/a.pdf"], await Find(fs, "kind:pdf"));
        Assert.Equal(["sftp://me@h/srv/c"], await Find(fs, "kind:folder"));
    }

    [Fact]
    public async Task HiddenFolders_AndLinks_AreNotEntered()
    {
        var fs = new FakeRemoteFs().File("/srv/.cache/x.log", 1).File("/elsewhere/y.log", 1).Link("/srv/loop", "/elsewhere").File("/srv/z.log", 1);
        Assert.Equal(["sftp://me@h/srv/z.log"], await Find(fs, "log"));
        Assert.Contains("sftp://me@h/srv/.cache/x.log", await Find(fs, "log", hidden: true));
    }

    [Fact]
    public async Task StopsAtTheFolderLimit_AndSkipsUnreadableFolders()
    {
        var fs = new FakeRemoteFs().File("/srv/a/hit1", 1).File("/srv/b/hit2", 1).File("/srv/c/hit3", 1).FailOn("/srv/b");
        var hits = await Find(fs, "hit");
        Assert.Equal(["sftp://me@h/srv/a/hit1", "sftp://me@h/srv/c/hit3"], hits.Order(StringComparer.Ordinal));
        Assert.True((await Find(fs, "hit", maxFolders: 2)).Count < 2);
    }

    [Fact]
    public async Task UnsafeNames_AreNeverResults()
    {
        var fs = new FakeRemoteFs().Folder("/srv").ListExtra("/srv", new RemoteItem("bad\nname", false, false, 1, default));
        Assert.Empty(await Find(fs, "name"));
    }
}
