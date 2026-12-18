using Binder.Core.Model;
using Binder.Core.Places;
using Binder.Core.Remote;
using Binder.Core.Shell;

namespace Binder.Core.Tests.Remote;

public class RemoteReaderTests
{
    private sealed class Kinds : IKindProvider { public string KindOf(string name, bool isFolder) => isFolder ? "Folder" : "K:" + Path.GetExtension(name); }
    private static readonly RemoteLocation Dir = RemoteLocation.Parse("sftp://me@h/dir")!;

    [Fact]
    public async Task Rows_HavePathNameSizeModifiedKind()
    {
        var when = new DateTime(2025, 5, 6, 7, 8, 9, DateTimeKind.Utc);
        var fs = new FakeRemoteFs().File("/dir/a.txt", new byte[12], when).Folder("/dir/sub");
        var r = await RemoteReader.ReadAsync(fs, Dir, showHidden: false, new Kinds(), default);
        Assert.Equal(ReadStatus.Ok, r.Status);
        var a = r.Entries.Single(e => e.Name == "a.txt");
        Assert.Equal("sftp://me@h/dir/a.txt", a.Path);
        Assert.Equal(12, a.Size);
        Assert.Equal(when.ToLocalTime(), a.Modified);
        Assert.Equal("K:.txt", a.Kind);
        Assert.False(a.IsFolder);
        var sub = r.Entries.Single(e => e.Name == "sub");
        Assert.True(sub.IsFolder);
        Assert.Null(sub.Size);
        Assert.Equal("sftp://me@h/dir/sub", sub.Path);
    }

    [Fact]
    public async Task DotFiles_AreHidden_AndLeftOutUnlessShown()
    {
        var fs = new FakeRemoteFs().File("/dir/.bashrc", 3).File("/dir/x", 1);
        Assert.Equal(["x"], (await RemoteReader.ReadAsync(fs, Dir, false, new Kinds(), default)).Entries.Select(e => e.Name));
        var all = (await RemoteReader.ReadAsync(fs, Dir, true, new Kinds(), default)).Entries;
        Assert.True(all.Single(e => e.Name == ".bashrc").IsHidden);
    }

    [Fact]
    public async Task Links_ToFolders_AreFolders()
    {
        var fs = new FakeRemoteFs().Folder("/target").File("/f", 5).Link("/dir/tolink", "/target").Link("/dir/tofile", "/f").Link("/dir/broken", "/gone");
        var r = (await RemoteReader.ReadAsync(fs, Dir, false, new Kinds(), default)).Entries;
        Assert.True(r.Single(e => e.Name == "tolink").IsFolder);
        Assert.False(r.Single(e => e.Name == "tofile").IsFolder);
        Assert.Equal(5, r.Single(e => e.Name == "tofile").Size);
        Assert.False(r.Single(e => e.Name == "broken").IsFolder);
    }

    [Fact]
    public async Task InvalidNames_AreLeftOut()
    {
        var fs = new FakeRemoteFs().Folder("/dir")
            .ListExtra("/dir", new RemoteItem("a/b", false, false, 1, default))
            .ListExtra("/dir", new RemoteItem("..", true, false, 0, default))
            .ListExtra("/dir", new RemoteItem("", false, false, 0, default))
            .File("/dir/ok", 1);
        var r = await RemoteReader.ReadAsync(fs, Dir, true, new Kinds(), default);
        Assert.Equal(["ok"], r.Entries.Select(e => e.Name));
        // The user is told they exist (#5): printable, never "." or ".." (every listing has those).
        Assert.Equal(["a/b", "(no name)"], r.Unsafe);
    }

    [Fact]
    public async Task UnsafeNames_ArePrintable()
    {
        var fs = new FakeRemoteFs().Folder("/dir").ListExtra("/dir", new RemoteItem("a\nC:\\x", false, false, 1, default));
        Assert.Equal(["a?C:\\x"], (await RemoteReader.ReadAsync(fs, Dir, true, new Kinds(), default)).Unsafe);
    }

    [Fact]
    public async Task MissingFolder_IsNotFound() =>
        Assert.Equal(ReadStatus.NotFound, (await RemoteReader.ReadAsync(new FakeRemoteFs(), Dir, false, new Kinds(), default)).Status);

    [Fact]
    public async Task RemoteException_IsAnErrorWithItsMessage()
    {
        var r = await RemoteReader.ReadAsync(new FakeRemoteFs().Folder("/dir").FailOn("/dir"), Dir, false, new Kinds(), default);
        Assert.Equal(ReadStatus.Error, r.Status);
        Assert.Equal("Permission denied: /dir", r.Message);
    }

    [Fact]
    public async Task RemotePlace_WhenOff_SaysServersAreOff()
    {
        var reader = new LocationReader(new FolderReader(new Kinds()));
        var r = await reader.ReadAsync("sftp://me@h/dir", false, default);
        Assert.Equal(ReadStatus.Error, r.Status);
        Assert.Contains("Servers are turned off", r.Message);
        reader.Remote = (loc, hidden, ct) => Task.FromResult(new ReadResult([], ReadStatus.Ok, loc.Path));
        Assert.Equal("/dir", (await reader.ReadAsync("sftp://me@h/dir", false, default)).Message);
    }
}
