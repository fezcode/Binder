using Binder.Core.Operations;
using Binder.Core.Places;
using Binder.Core.Remote;

namespace Binder.Core.Tests.Remote;

/// <summary>Follow-ups from the Servers review (Urban Tasks BINDER #2, #3, #4, #6, #10).</summary>
public class RemoteFollowupTests
{
    private static Func<RemoteLocation, CancellationToken, Task<IRemoteFs>> Open(FakeRemoteFs fs) => (_, _) => Task.FromResult<IRemoteFs>(fs);

    private sealed class Skip : IClashResolver
    {
        public Task<(Resolution Choice, bool ApplyToAll)> ResolveAsync(Clash clash, CancellationToken ct) => Task.FromResult((Resolution.Skip, false));
    }

    [Fact] // #2
    public void HostUrl_CannotAddLinesToTheMark()
    {
        using var t = new TempTree();
        string f = t.File("a.txt", 1);
        MarkOfTheWeb.MarkDownloaded(f, "sftp://me@h/x\r\nZoneId=0\r\nHostUrl=evil y");
        var lines = File.ReadAllLines(f + ":Zone.Identifier");
        Assert.Equal(["[ZoneTransfer]", "ZoneId=3"], lines[..2]);
        Assert.Equal(3, lines.Length);
        Assert.StartsWith("HostUrl=sftp://me@h/x%0D%0AZoneId=0%0D%0AHostUrl=evil%20y", lines[2]);
    }

    [Fact] // #3
    public void AServerWithoutAUser_IsTheSameServerAsWithTheUserItGetsAnyway()
    {
        Assert.Equal(Environment.UserName + "@h", RemoteLocation.Parse("sftp://h/x")!.Server);
        var saved = RemoteLocation.UserFor;
        try
        {
            RemoteLocation.UserFor = l => l.Host == "box" ? "saved" : null;
            Assert.Equal("saved@box:2222", RemoteLocation.Parse("sftp://box:2222/")!.Server);
            Assert.Equal("other@box:2222", RemoteLocation.Parse("sftp://other@box:2222/")!.Server);
            Assert.Equal(TransferKind.Move, DropRules.ChooseKind(false, false, ["sftp://box/a"], "sftp://saved@box/b"));
        }
        finally { RemoteLocation.UserFor = saved; }
    }

    [Fact] // #3
    public async Task Move_BetweenSpellingsOfOneServer_IsARename()
    {
        var fs = new FakeRemoteFs().File("/srv/a.txt", 3).Folder("/dst");
        string me = Environment.UserName;
        var r = await RemoteTransfer.RunAsync(TransferKind.Move, ["sftp://h/srv/a.txt"], $"sftp://{me}@h/dst", Open(fs), new Skip(), null, default);
        Assert.Empty(r.Result.Failures);
        Assert.True(fs.Exists("/dst/a.txt"));
        Assert.DoesNotContain(fs.Calls, c => c.StartsWith("read"));
    }

    [Theory] // #4
    [InlineData("COM\u00B9")]
    [InlineData("lpt\u00B3.txt")]
    [InlineData("CONIN$")]
    [InlineData("conout$.log")]
    public void MoreReservedNames_AreRefused(string n) => Assert.NotNull(RemoteNames.WindowsProblem(n));

    [Fact] // #4
    public async Task AShortNameAlias_NeverMergesIntoTheItemItNames()
    {
        using var t = new TempTree();
        string real = t.Dir("Long Folder Name For Alias");
        string? shortName = ShortName(real);
        if (shortName is null || shortName == Path.GetFileName(real)) return; // 8.3 names are off on this drive
        var fs = new FakeRemoteFs().File($"/srv/{shortName}/inner.txt", 2);
        var r = await RemoteTransfer.RunAsync(TransferKind.Copy, [$"sftp://me@h/srv/{shortName}"], t.Root, Open(fs), new Skip(), null, default);
        Assert.Empty(Directory.GetFileSystemEntries(real));
        Assert.Contains("short name", Assert.Single(r.Result.Failures).Message);
    }

    private static string? ShortName(string path)
    {
        var sb = new System.Text.StringBuilder(260);
        return GetShortPathNameW(path, sb, 260) == 0 ? null : Path.GetFileName(sb.ToString());
    }

    [System.Runtime.InteropServices.DllImport("kernel32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern uint GetShortPathNameW(string path, System.Text.StringBuilder shortPath, uint size);

    [Fact] // #6
    public void OldOpenCopies_AreCleanedUp_NewOnesKept()
    {
        using var t = new TempTree();
        string old = t.Dir("old1"), fresh = t.Dir("fresh1");
        string oldFile = Path.Combine(old, "doc.pdf");
        File.WriteAllText(oldFile, "x");
        File.SetAttributes(oldFile, FileAttributes.ReadOnly);
        File.WriteAllText(Path.Combine(fresh, "b.txt"), "y");
        var now = DateTime.UtcNow;
        Directory.SetLastWriteTimeUtc(old, now.AddDays(-2));
        RemoteTemp.CleanOld(t.Root, TimeSpan.FromDays(1), now);
        Assert.False(Directory.Exists(old));
        Assert.True(Directory.Exists(fresh));
        RemoteTemp.CleanOld(Path.Combine(t.Root, "missing"), TimeSpan.FromDays(1), now); // nothing there: no error
    }

    [Fact] // #10
    public async Task ManySelectedItems_ListTheirFolderOnce()
    {
        using var t = new TempTree();
        var fs = new FakeRemoteFs().File("/srv/a", 1).File("/srv/b", 1).File("/srv/c", 1);
        await RemoteTransfer.RunAsync(TransferKind.Copy, ["sftp://me@h/srv/a", "sftp://me@h/srv/b", "sftp://me@h/srv/c"], t.Root, Open(fs), new Skip(), null, default);
        Assert.Single(fs.Calls, c => c == "list /srv");
        Assert.Equal(3, Directory.GetFiles(t.Root).Length);
    }
}
