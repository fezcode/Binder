using Binder.Core.Remote;

namespace Binder.Core.Tests.Remote;

public class RemoteActionsTests
{
    private static RemoteLocation L(string path) => RemoteLocation.Parse("sftp://me@h" + path)!;

    [Fact]
    public async Task Delete_Recurses()
    {
        var fs = new FakeRemoteFs().File("/srv/d/a", 1).File("/srv/d/e/b", 1).File("/srv/f", 1);
        var r = await RemoteActions.DeleteAsync(fs, [L("/srv/d"), L("/srv/f")], null, default);
        Assert.Empty(r.Failures);
        Assert.False(fs.Exists("/srv/d") || fs.Exists("/srv/f"));
        Assert.Equal(2, r.Done.Count);
    }

    [Fact]
    public async Task Delete_NeverTouchesLinks_AndReportsThem()
    {
        // SFTP libraries resolve a link before deleting it, so deleting "the link" could delete what it points to.
        var fs = new FakeRemoteFs().File("/keep/precious", 3).File("/srv/d/a", 1).Link("/srv/d/tofolder", "/keep").Link("/srv/d/tofile", "/keep/precious").Link("/srv/top", "/keep/precious");
        var r = await RemoteActions.DeleteAsync(fs, [L("/srv/d"), L("/srv/top")], null, default);
        Assert.True(fs.Exists("/keep/precious") && fs.Exists("/srv/d/tofile") && fs.Exists("/srv/d/tofolder") && fs.Exists("/srv/top"));
        Assert.False(fs.Exists("/srv/d/a"));
        Assert.DoesNotContain(fs.Calls, c => c.StartsWith("delete /srv/d/to") || c == "delete /srv/top" || c.StartsWith("rmdir /srv/d"));
        Assert.Equal(3, r.Failures.Count(f => f.Message.Contains("link")));
        Assert.Empty(r.Done);
    }

    [Fact]
    public async Task Rename_RefusesLinks()
    {
        var fs = new FakeRemoteFs().File("/t", 1).Link("/srv/l", "/t");
        var r = await RemoteActions.RenameAsync(fs, L("/srv/l"), "m", default);
        Assert.Contains("link", Assert.Single(r.Failures).Message);
        Assert.True(fs.Exists("/srv/l"));
        Assert.DoesNotContain(fs.Calls, c => c.StartsWith("rename"));
    }

    [Fact]
    public async Task Delete_PartialFailure_IsReported()
    {
        var fs = new FakeRemoteFs().File("/srv/d/a", 1).File("/srv/d/locked", 1).FailOn("/srv/d/locked");
        var r = await RemoteActions.DeleteAsync(fs, [L("/srv/d")], null, default);
        Assert.Contains(r.Failures, f => f.Path == "sftp://me@h/srv/d/locked");
        Assert.True(fs.Exists("/srv/d/locked"));
        Assert.False(fs.Exists("/srv/d/a"));
        Assert.Empty(r.Done);
    }

    [Fact]
    public async Task Rename_RefusesInvalidNames_AndExistingTargets()
    {
        var fs = new FakeRemoteFs().File("/srv/a", 1).File("/srv/b", 1);
        Assert.NotEmpty((await RemoteActions.RenameAsync(fs, L("/srv/a"), "x/y", default)).Failures);
        Assert.NotEmpty((await RemoteActions.RenameAsync(fs, L("/srv/a"), "..", default)).Failures);
        Assert.Contains("already", (await RemoteActions.RenameAsync(fs, L("/srv/a"), "b", default)).Failures[0].Message);
        var ok = await RemoteActions.RenameAsync(fs, L("/srv/a"), "c", default);
        Assert.Equal(("sftp://me@h/srv/a", "sftp://me@h/srv/c"), Assert.Single(ok.Done));
        Assert.True(fs.Exists("/srv/c"));
    }

    [Fact]
    public async Task NewFolder_PicksAFreeName()
    {
        var fs = new FakeRemoteFs().Folder("/srv/New folder");
        var r = await RemoteActions.NewFolderAsync(fs, L("/srv"), default);
        Assert.Equal("sftp://me@h/srv/New folder (2)", Assert.Single(r.Done).To);
        Assert.True(fs.Exists("/srv/New folder (2)"));
    }
}
