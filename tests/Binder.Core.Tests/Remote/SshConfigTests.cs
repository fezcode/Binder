using Binder.Core.Remote;

namespace Binder.Core.Tests.Remote;

public class SshConfigTests
{
    private const string Sample = """
        # my servers
        Host box
            HostName 192.168.1.20
            User me
            Port 2222
            IdentityFile ~/.ssh/box_key

        Host pi pi.local
          hostname raspberrypi.lan
          IdentityFile "C:\Keys\pi key"

        Host *.example.com !bad.example.com
            User web

        Host *
            User fallback
            Port 22
            ServerAliveInterval 30

        Match host something
            User ignored
        """;

    private static readonly string Home = @"C:\Users\someone";

    [Fact]
    public void Aliases_AreTheNamedHosts_NotPatterns()
    {
        var c = SshConfig.Parse(Sample, Home);
        Assert.Equal(["box", "pi", "pi.local"], c.Aliases);
    }

    [Fact]
    public void Resolve_FirstValueWins_AcrossMatchingBlocks()
    {
        var c = SshConfig.Parse(Sample, Home);
        var box = c.Resolve("box")!;
        Assert.Equal("192.168.1.20", box.HostName);
        Assert.Equal("me", box.User);
        Assert.Equal(2222, box.Port);
        Assert.Equal(@"C:\Users\someone\.ssh\box_key", box.IdentityFile);

        var pi = c.Resolve("PI.local")!; // host names compare without case
        Assert.Equal("raspberrypi.lan", pi.HostName);
        Assert.Equal("fallback", pi.User);
        Assert.Equal(@"C:\Keys\pi key", pi.IdentityFile);
    }

    [Fact]
    public void Patterns_AndNegation_Apply()
    {
        var c = SshConfig.Parse(Sample, Home);
        Assert.Equal("web", c.Resolve("a.example.com")!.User);
        Assert.Equal("fallback", c.Resolve("bad.example.com")!.User);
        var other = c.Resolve("unknown.host")!;
        Assert.Null(other.HostName);
        Assert.Equal("fallback", other.User);
    }

    [Fact]
    public void NoConfig_IsEmpty()
    {
        var c = SshConfig.Parse("", Home);
        Assert.Empty(c.Aliases);
        Assert.Null(c.Resolve("box"));
        Assert.Empty(SshConfig.Load(Path.Combine(Path.GetTempPath(), "no-such-ssh-config"), Home).Aliases);
    }

    [Fact]
    public void EqualsSigns_AndBadPorts_AreHandled()
    {
        var c = SshConfig.Parse("Host a\n  Port=notanumber\n  HostName=a.lan\nHost b\n  Port 70000\n", Home);
        Assert.Equal("a.lan", c.Resolve("a")!.HostName);
        Assert.Null(c.Resolve("a")!.Port);
        Assert.Null(c.Resolve("b")!.Port);
    }
}
