using Binder.Core.Places;
using Binder.Core.Remote;

namespace Binder.Core.Tests.Remote;

public class RemoteLocationTests
{
    [Theory]
    [InlineData("sftp://me@example.com/home/me", "me", "example.com", 22, "/home/me")]
    [InlineData("sftp://me@example.com:2222/", "me", "example.com", 2222, "/")]
    [InlineData("sftp://example.com", null, "example.com", 22, "/")]
    [InlineData("sftp://me@[::1]:2200/a//b/", "me", "::1", 2200, "/a/b")]
    [InlineData("SFTP://me@Example.COM/x y", "me", "Example.COM", 22, "/x y")]
    public void Parse_ReadsUserHostPortPath(string text, string? user, string host, int port, string path)
    {
        var l = RemoteLocation.Parse(text);
        Assert.NotNull(l);
        Assert.Equal(user, l.User);
        Assert.Equal(host, l.Host);
        Assert.Equal(port, l.Port);
        Assert.Equal(path, l.Path);
    }

    [Theory]
    [InlineData("sftp://")]
    [InlineData("sftp://me@/x")]
    [InlineData("sftp://h:0/")]
    [InlineData("sftp://h:70000/")]
    [InlineData("sftp://h/a/../b")]
    [InlineData("sftp://h/./a")]
    [InlineData("sftp://h/a\0b")]
    [InlineData("ssh://h/")]
    [InlineData(@"C:\x")]
    public void Parse_RefusesWhatIsNotAPlainServerPath(string text) => Assert.Null(RemoteLocation.Parse(text));

    [Theory]
    [InlineData("sftp://me:secret@h/x")]
    [InlineData("sftp://me:@h/")]
    public void Parse_RefusesPasswordsInTheAddress(string text) => Assert.Null(RemoteLocation.Parse(text));

    [Fact]
    public void Format_RoundTrips_AndOmitsPort22()
    {
        Assert.Equal("sftp://me@h/a", RemoteLocation.Parse("sftp://me@h:22/a")!.Format());
        Assert.Equal("sftp://me@h:2222/a", RemoteLocation.Parse("sftp://me@h:2222/a")!.Format());
        Assert.Equal("sftp://me@[::1]:2200/", RemoteLocation.Parse("sftp://me@[::1]:2200")!.Format());
        Assert.Equal("sftp://h/", RemoteLocation.Parse("SFTP://h")!.Format());
        Assert.Equal("me@h:2222", RemoteLocation.Parse("sftp://me@H:2222/a")!.Server);
    }

    [Fact]
    public void ChildAndParent_WalkTheTree()
    {
        var a = RemoteLocation.Parse("sftp://me@h/a")!;
        Assert.Equal("/a/b", a.Child("b").Path);
        Assert.Equal("/b", a.Parent!.Child("b").Path);
        Assert.Equal("/a", a.Child("b").Parent!.Path);
        Assert.Null(a.Parent!.Parent);
        Assert.Equal("a", a.Name);
        Assert.Equal("", a.Parent.Name);
        Assert.Throws<ArgumentException>(() => a.Child(".."));
        Assert.Throws<ArgumentException>(() => a.Child("x/y"));
    }

    [Fact]
    public void Location_KnowsRemotePlaces()
    {
        Assert.Equal(LocationKind.Remote, Location.KindOf("sftp://me@h/a/b"));
        Assert.True(Location.IsRemote("sftp://me@h/"));
        Assert.True(Location.IsVirtual("sftp://me@h/"));
        Assert.True(Location.IsWritable("sftp://me@h/"));
        Assert.Equal("me@h", Location.Title("sftp://me@h/"));
        Assert.Equal("b", Location.Title("sftp://me@h/a/b"));
        Assert.Equal(LocationKind.Folder, Location.KindOf(@"C:\sftp"));
    }
}
