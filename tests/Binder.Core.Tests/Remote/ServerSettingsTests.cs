using Binder.Core.Remote;
using Binder.Core.Settings;

namespace Binder.Core.Tests.Remote;

public class ServerSettingsTests
{
    [Fact]
    public void Defaults_ServersOff_NoServers()
    {
        var s = new BinderSettings();
        Assert.False(s.ServersEnabled);
        Assert.Empty(s.Servers);
    }

    [Fact]
    public void Servers_RoundTripThroughTheFile_WithoutSecrets()
    {
        using var t = new TempTree();
        string file = Path.Combine(t.Root, "settings.json");
        var s = new BinderSettings { ServersEnabled = true };
        s.Servers.Add(new ServerEntry("Box", "box.example", 2222, "me", @"C:\keys\id", "/srv"));
        s.Save(file);
        string json = File.ReadAllText(file);
        Assert.DoesNotContain("Password", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Passphrase", json, StringComparison.OrdinalIgnoreCase);
        var back = BinderSettings.Load(file);
        Assert.True(back.ServersEnabled);
        Assert.Equal(new ServerEntry("Box", "box.example", 2222, "me", @"C:\keys\id", "/srv"), Assert.Single(back.Servers));
    }

    [Fact]
    public void FindServer_MatchesHostPortUser()
    {
        var s = new BinderSettings();
        s.Servers.Add(new ServerEntry("A", "Box.example", 22, "me"));
        s.Servers.Add(new ServerEntry("B", "box.example", 2222));
        Assert.Equal("A", s.FindServer(RemoteLocation.Parse("sftp://me@box.EXAMPLE/x")!)?.Name);
        Assert.Equal("A", s.FindServer(RemoteLocation.Parse("sftp://box.example/x")!)?.Name);
        Assert.Null(s.FindServer(RemoteLocation.Parse("sftp://you@box.example/x")!));
        Assert.Equal("B", s.FindServer(RemoteLocation.Parse("sftp://anyone@box.example:2222/")!)?.Name);
        Assert.Equal("sftp://me@Box.example/", BinderSettings.RootOf(s.Servers[0]).Format());
    }
}
