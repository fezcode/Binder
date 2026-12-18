using Binder.Core.Operations;
using Binder.Core.Remote;

namespace Binder.Core.Tests.Remote;

public class RemoteTransferTests
{
    /// <summary>Answers clashes from a queue and records what was asked.</summary>
    private sealed class Answers(params Resolution[] answers) : IClashResolver
    {
        private readonly Queue<Resolution> queue = new(answers);
        public List<Clash> Asked { get; } = [];
        public Task<(Resolution Choice, bool ApplyToAll)> ResolveAsync(Clash clash, CancellationToken ct)
        {
            Asked.Add(clash);
            return Task.FromResult((queue.Count > 0 ? queue.Dequeue() : Resolution.Skip, false));
        }
    }

    private sealed class Recorder : IProgress<OpProgress> { public List<OpProgress> Reports { get; } = []; public void Report(OpProgress p) => Reports.Add(p); }

    private const string Me = "sftp://me@h";
    private static Func<RemoteLocation, CancellationToken, Task<IRemoteFs>> Open(FakeRemoteFs fs) => (_, _) => Task.FromResult<IRemoteFs>(fs);
    private static Func<RemoteLocation, CancellationToken, Task<IRemoteFs>> Open(FakeRemoteFs a, FakeRemoteFs b) =>
        (l, _) => Task.FromResult<IRemoteFs>(l.Host == "h" ? a : b);

    private static Task<RemoteTransferResult> Run(TransferKind kind, string[] sources, string dest, Func<RemoteLocation, CancellationToken, Task<IRemoteFs>> open,
        IClashResolver? answers = null, IProgress<OpProgress>? progress = null, CancellationToken ct = default) =>
        RemoteTransfer.RunAsync(kind, sources, dest, open, answers ?? new Answers(), progress, ct);

    [Fact]
    public async Task Upload_FileAndFolder_ArrivesWithTimes()
    {
        using var t = new TempTree();
        var when = new DateTime(2024, 3, 4, 5, 6, 7, DateTimeKind.Local);
        string file = t.File("a.bin", 3000, when);
        t.File(@"dir\inner\b.txt", 10, when);
        var fs = new FakeRemoteFs().Folder("/up");
        var r = await Run(TransferKind.Copy, [file, Path.Combine(t.Root, "dir")], $"{Me}/up", Open(fs));
        Assert.Empty(r.Result.Failures);
        Assert.Equal(File.ReadAllBytes(file), fs.Data("/up/a.bin"));
        Assert.Equal(10, fs.Data("/up/dir/inner/b.txt").Length);
        Assert.Equal(when.ToUniversalTime(), fs.ModifiedOf("/up/a.bin"));
        Assert.Contains(r.Result.Done, d => d.To == $"{Me}/up/a.bin");
        Assert.Contains(r.Result.Done, d => d.To == $"{Me}/up/dir");
        Assert.True(File.Exists(file)); // a copy leaves the source
        Assert.Empty(r.LocalSourcesToRecycle);
        Assert.DoesNotContain(fs.AllPaths, p => p.EndsWith(".binderpart"));
    }

    [Fact]
    public async Task Download_FileAndFolder_ArrivesMarked()
    {
        using var t = new TempTree();
        var when = new DateTime(2023, 1, 2, 3, 4, 5, DateTimeKind.Utc);
        var fs = new FakeRemoteFs().File("/srv/a.bin", new byte[] { 1, 2, 3 }, when).File("/srv/d/e/f.txt", 4);
        var r = await Run(TransferKind.Copy, [$"{Me}/srv/a.bin", $"{Me}/srv/d"], t.Root, Open(fs));
        Assert.Empty(r.Result.Failures);
        string a = Path.Combine(t.Root, "a.bin");
        Assert.Equal(new byte[] { 1, 2, 3 }, File.ReadAllBytes(a));
        Assert.Equal(when, File.GetLastWriteTimeUtc(a));
        Assert.Equal(4, new FileInfo(Path.Combine(t.Root, @"d\e\f.txt")).Length);
        Assert.Contains("ZoneId=3", File.ReadAllText(a + ":Zone.Identifier"));
        Assert.Empty(Directory.GetFiles(t.Root, "*.binderpart", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task Download_HostileNames_NeverEscapeAndAreReported()
    {
        using var outer = new TempTree();
        string dest = Path.Combine(outer.Root, "dest");
        Directory.CreateDirectory(dest);
        var fs = new FakeRemoteFs().File("/srv/d/ok.txt", 2);
        foreach (var bad in new[] { "..", "a/b", "CON", "x.", "a:b", "n\0ul", @"..\..\escape", "" })
            fs.ListExtra("/srv/d", new RemoteItem(bad, false, false, 5, default));
        fs.ListExtra("/srv/d", new RemoteItem("..", true, false, 0, default));
        var r = await Run(TransferKind.Copy, [$"{Me}/srv/d"], dest, Open(fs));
        Assert.True(File.Exists(Path.Combine(dest, @"d\ok.txt")));
        Assert.Equal([Path.Combine(dest, "d"), Path.Combine(dest, @"d\ok.txt")],
            Directory.GetFileSystemEntries(dest, "*", SearchOption.AllDirectories).Order());
        Assert.Equal([dest], Directory.GetFileSystemEntries(outer.Root, "*", SearchOption.AllDirectories).Where(p => !p.StartsWith(dest + "\\")));
        Assert.True(r.Result.Failures.Count >= 8);
        Assert.Contains(r.Result.Failures, f => f.Message.Contains("reserves"));
        Assert.Contains(r.Result.Failures, f => f.Message.Contains("ends with a dot"));
    }

    [Fact]
    public async Task Download_CaseTwins_GoThroughTheClashPrompt()
    {
        using var t = new TempTree();
        var fs = new FakeRemoteFs().File("/srv/d/a.txt", 1).File("/srv/d/A.txt", 2);
        var answers = new Answers(Resolution.KeepBoth);
        var r = await Run(TransferKind.Copy, [$"{Me}/srv/d"], t.Root, Open(fs), answers);
        Assert.Single(answers.Asked);
        Assert.Equal(2, Directory.GetFiles(Path.Combine(t.Root, "d")).Length);
        Assert.Empty(r.Result.Failures);
    }

    [Fact]
    public async Task Clash_Replace_OnlyOverwritesWhatWasAnswered()
    {
        using var t = new TempTree();
        t.File("one.txt", 1);
        t.File("two.txt", 1);
        var fs = new FakeRemoteFs().File("/srv/one.txt", 7).File("/srv/two.txt", 9);
        var answers = new Answers(Resolution.Replace, Resolution.Skip);
        await Run(TransferKind.Copy, [$"{Me}/srv/one.txt", $"{Me}/srv/two.txt"], t.Root, Open(fs), answers);
        Assert.Equal(2, answers.Asked.Count);
        Assert.Equal(7, new FileInfo(Path.Combine(t.Root, "one.txt")).Length);
        Assert.Equal(1, new FileInfo(Path.Combine(t.Root, "two.txt")).Length);
    }

    [Fact]
    public async Task Clash_KeepBoth_UsesKeepBothName()
    {
        using var t = new TempTree();
        string file = t.File("r.txt", 3);
        var fs = new FakeRemoteFs().File("/srv/r.txt", 1);
        await Run(TransferKind.Copy, [file], $"{Me}/srv", Open(fs), new Answers(Resolution.KeepBoth));
        Assert.Equal(3, fs.Data("/srv/r (2).txt").Length);
        Assert.Single(fs.Data("/srv/r.txt"));
    }

    [Fact]
    public async Task Clash_FolderOntoFolder_Merges()
    {
        using var t = new TempTree();
        t.File(@"d\new.txt", 2);
        var fs = new FakeRemoteFs().File("/srv/d/old.txt", 1);
        var answers = new Answers(Resolution.Merge);
        await Run(TransferKind.Copy, [Path.Combine(t.Root, "d")], $"{Me}/srv", Open(fs), answers);
        Assert.True(answers.Asked.Single().BothFolders);
        Assert.True(fs.Exists("/srv/d/old.txt"));
        Assert.True(fs.Exists("/srv/d/new.txt"));
    }

    [Fact]
    public async Task CopyIntoSameRemoteFolder_MakesACopyName()
    {
        var fs = new FakeRemoteFs().File("/srv/n.txt", 4);
        var r = await Run(TransferKind.Copy, [$"{Me}/srv/n.txt"], $"{Me}/srv", Open(fs));
        Assert.Empty(r.Result.Failures);
        Assert.Equal(fs.Data("/srv/n.txt"), fs.Data("/srv/" + Names.CopyName("n.txt", _ => false)));
    }

    [Fact]
    public async Task FolderIntoItself_IsRefused()
    {
        var fs = new FakeRemoteFs().Folder("/srv/d/sub");
        var r = await Run(TransferKind.Move, [$"{Me}/srv/d"], $"{Me}/srv/d/sub", Open(fs));
        Assert.Equal("You can't move a folder into itself.", r.Refusal);
        Assert.True(fs.Exists("/srv/d/sub"));
    }

    [Fact]
    public async Task Cancel_MidFile_LeavesNoPartialOrPartFile()
    {
        using var t = new TempTree();
        var fs = new FakeRemoteFs().File("/srv/big.bin", 3_000_000);
        using var cts = new CancellationTokenSource();
        fs.OnRead = (_, pos) => { if (pos > 1_000_000) cts.Cancel(); };
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Run(TransferKind.Copy, [$"{Me}/srv/big.bin"], t.Root, Open(fs), ct: cts.Token));
        Assert.Empty(Directory.GetFileSystemEntries(t.Root));

        string local = t.File("up.bin", 3_000_000);
        using var cts2 = new CancellationTokenSource();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            RemoteTransfer.RunAsync(TransferKind.Copy, [local], $"{Me}/srv", Open(fs), new Answers(), new SyncProgress(p => { if (p.DoneWork > 1_000_000) cts2.Cancel(); }), cts2.Token));
        Assert.False(fs.Exists("/srv/up.bin"));
        Assert.False(fs.Exists("/srv/up.bin.binderpart"));
    }

    private sealed class SyncProgress(Action<OpProgress> act) : IProgress<OpProgress> { public void Report(OpProgress p) => act(p); }

    [Fact]
    public async Task FailedRead_MidFile_IsReported_AndLeavesNoPartFile()
    {
        using var t = new TempTree();
        var fs = new FakeRemoteFs().File("/srv/x.bin", 500_000).ThrowAfterBytes("/srv/x.bin", 100_000).File("/srv/y.bin", 10);
        var r = await Run(TransferKind.Copy, [$"{Me}/srv/x.bin", $"{Me}/srv/y.bin"], t.Root, Open(fs));
        Assert.Equal($"{Me}/srv/x.bin", Assert.Single(r.Result.Failures).Path);
        Assert.Equal(["y.bin"], Directory.GetFileSystemEntries(t.Root).Select(Path.GetFileName));
    }

    [Fact]
    public async Task Move_WithinServer_Renames()
    {
        var fs = new FakeRemoteFs().File("/srv/a/f.txt", 3).File("/srv/a/sub/g.txt", 2).Folder("/srv/b");
        var r = await Run(TransferKind.Move, [$"{Me}/srv/a/f.txt", $"{Me}/srv/a/sub"], $"{Me}/srv/b", Open(fs));
        Assert.Empty(r.Result.Failures);
        Assert.True(fs.Exists("/srv/b/f.txt") && fs.Exists("/srv/b/sub/g.txt"));
        Assert.False(fs.Exists("/srv/a/f.txt") || fs.Exists("/srv/a/sub"));
        Assert.DoesNotContain(fs.Calls, c => c.StartsWith("read") || c.StartsWith("create"));
    }

    [Fact]
    public async Task Move_AcrossServers_DeletesSourcesAfterCopy()
    {
        var a = new FakeRemoteFs().File("/srv/d/f.txt", 3).File("/srv/g.txt", 1);
        var b = new FakeRemoteFs().Folder("/in");
        var r = await Run(TransferKind.Move, [$"{Me}/srv/d", $"{Me}/srv/g.txt"], "sftp://me@other/in", Open(a, b));
        Assert.Empty(r.Result.Failures);
        Assert.Equal(3, b.Data("/in/d/f.txt").Length);
        Assert.True(b.Exists("/in/g.txt"));
        Assert.False(a.Exists("/srv/d") || a.Exists("/srv/g.txt"));
    }

    [Fact]
    public async Task Move_Upload_ReturnsLocalSourcesToRecycle()
    {
        using var t = new TempTree();
        string f = t.File("f.txt", 3);
        t.File(@"d\x.txt", 1);
        var fs = new FakeRemoteFs().Folder("/srv");
        var r = await Run(TransferKind.Move, [f, Path.Combine(t.Root, "d")], $"{Me}/srv", Open(fs));
        Assert.Equal([f, Path.Combine(t.Root, "d")], r.LocalSourcesToRecycle);
        Assert.True(File.Exists(f)); // the engine never deletes local files itself
    }

    [Fact]
    public async Task Move_FailedItem_KeepsItsSource()
    {
        using var t = new TempTree();
        string ok = t.File("ok.txt", 3), bad = t.File("bad.txt", 3);
        t.File(@"d\inner.txt", 1);
        t.File(@"d\fails.txt", 1);
        var fs = new FakeRemoteFs().Folder("/srv").FailOn("/srv/bad.txt.binderpart").FailOn("/srv/d/fails.txt.binderpart");
        var r = await Run(TransferKind.Move, [ok, bad, Path.Combine(t.Root, "d")], $"{Me}/srv", Open(fs));
        Assert.Equal([ok], r.LocalSourcesToRecycle);
        Assert.Equal(2, r.Result.Failures.Count);

        var remote = new FakeRemoteFs().File("/srv/ok.txt", 1).File("/srv/bad.txt", 1);
        remote.ThrowAfterBytes("/srv/bad.txt", 0);
        await Run(TransferKind.Move, [$"{Me}/srv/ok.txt", $"{Me}/srv/bad.txt"], t.Dir("down"), Open(remote));
        Assert.False(remote.Exists("/srv/ok.txt"));
        Assert.True(remote.Exists("/srv/bad.txt"));
    }

    [Fact]
    public async Task Move_SkippedClash_KeepsItsSource()
    {
        using var t = new TempTree();
        t.File("x.txt", 1);
        var fs = new FakeRemoteFs().File("/srv/x.txt", 5);
        await Run(TransferKind.Move, [$"{Me}/srv/x.txt"], t.Root, Open(fs), new Answers(Resolution.Skip));
        Assert.True(fs.Exists("/srv/x.txt"));
    }

    [Fact]
    public async Task LinkToFolder_IsNotFollowed_AndReported()
    {
        using var t = new TempTree();
        var fs = new FakeRemoteFs().File("/elsewhere/secret", 3).File("/srv/d/f.txt", 1).Link("/srv/d/loop", "/elsewhere").File("/target.txt", 6).Link("/srv/d/lf", "/target.txt");
        var r = await Run(TransferKind.Copy, [$"{Me}/srv/d"], t.Root, Open(fs));
        Assert.False(Directory.Exists(Path.Combine(t.Root, @"d\loop")));
        Assert.Equal(6, new FileInfo(Path.Combine(t.Root, @"d\lf")).Length); // a link to a file copies the file
        Assert.Contains("link", Assert.Single(r.Result.Failures).Message);
    }

    [Fact]
    public async Task Move_OfALink_CopiesButNeverDeletesOrRenamesIt()
    {
        using var t = new TempTree();
        var fs = new FakeRemoteFs().File("/real.txt", 4).Link("/srv/l", "/real.txt").Folder("/srv/other");
        var down = await Run(TransferKind.Move, [$"{Me}/srv/l"], t.Root, Open(fs));
        Assert.Equal(4, new FileInfo(Path.Combine(t.Root, "l")).Length);
        Assert.True(fs.Exists("/srv/l") && fs.Exists("/real.txt"));
        Assert.Contains("link", Assert.Single(down.Result.Failures).Message);

        var within = await Run(TransferKind.Move, [$"{Me}/srv/l"], $"{Me}/srv/other", Open(fs));
        Assert.True(fs.Exists("/srv/l") && fs.Exists("/real.txt"));
        Assert.DoesNotContain(fs.Calls, c => c.StartsWith("rename /srv/l") || c.StartsWith("delete /srv/l"));
        Assert.Contains("link", Assert.Single(within.Result.Failures).Message);
    }

    [Fact]
    public async Task Replace_OverALink_IsNeverOffered()
    {
        using var t = new TempTree();
        string file = t.File("r.txt", 3);
        var fs = new FakeRemoteFs().File("/precious", 9).Link("/srv/r.txt", "/precious");
        var answers = new Answers(Resolution.Replace);
        await Run(TransferKind.Copy, [file], $"{Me}/srv", Open(fs), answers);
        Assert.False(answers.Asked.Single().CanReplace);
        Assert.Equal(9, fs.Data("/precious").Length);
        Assert.Equal(3, fs.Data("/srv/r (2).txt").Length);
    }

    [Fact]
    public async Task Progress_OnASlowLink_StillReportsEveryHalfSecond()
    {
        using var t = new TempTree();
        var fs = new FakeRemoteFs().File("/srv/slow", 700_000);
        fs.OnRead = (_, _) => Thread.Sleep(350); // ~0.7 MB/s: a megabyte would take well over a second
        var rec = new Recorder();
        await Run(TransferKind.Copy, [$"{Me}/srv/slow"], t.Root, Open(fs), progress: rec);
        Assert.Contains(rec.Reports, p => p.DoneWork is > 0 and < 700_000);
    }

    [Fact]
    public async Task MixedLocalAndServerSources_AreRefused()
    {
        using var t = new TempTree();
        string local = t.File("secret.txt", 3);
        var fs = new FakeRemoteFs().File("/srv/a", 1).Folder("/dst");
        var r = await Run(TransferKind.Copy, [$"{Me}/srv/a", local], $"{Me}/dst", Open(fs));
        Assert.NotNull(r.Refusal);
        Assert.False(fs.Exists("/dst/secret.txt") || fs.Exists("/dst/a"));
    }

    [Fact]
    public async Task Replace_OfCaseTwins_NeverOverwritesWhatThisRunCopied()
    {
        using var t = new TempTree();
        t.File("a", 1);
        var fs = new FakeRemoteFs().File("/srv/d/A", 2).File("/srv/d/a", 3);
        var answers = new ApplyAll(Resolution.Replace);
        string dest = t.Root;
        var r = await Run(TransferKind.Move, [$"{Me}/srv/d/A", $"{Me}/srv/d/a"], dest, Open(fs), answers);
        // Whatever was chosen, both server files' contents still exist somewhere.
        var sizes = Directory.GetFiles(dest).Select(f => new FileInfo(f).Length).Concat(fs.AllPaths.Where(p => p.StartsWith("/srv/d/")).Select(p => (long)fs.Data(p).Length)).ToList();
        Assert.Contains(2L, sizes);
        Assert.Contains(3L, sizes);
    }

    private sealed class ApplyAll(Resolution r) : IClashResolver
    {
        public Task<(Resolution Choice, bool ApplyToAll)> ResolveAsync(Clash clash, CancellationToken ct) => Task.FromResult((r, true));
    }

    [Fact]
    public async Task ADroppedStream_IsReported_AndLeavesNoPartFile()
    {
        using var t = new TempTree();
        // A real SFTP stream throws SSH.NET's own exceptions when the connection dies, not IOException.
        var fs = new FakeRemoteFs().File("/srv/x", 600_000).ThrowAfterBytes("/srv/x", 300_000, () => new InvalidOperationException("Client not connected.")).File("/srv/y", 5);
        var r = await Run(TransferKind.Move, [$"{Me}/srv/x", $"{Me}/srv/y"], t.Root, Open(fs));
        Assert.Equal($"{Me}/srv/x", Assert.Single(r.Result.Failures).Path);
        Assert.Equal(["y"], Directory.GetFileSystemEntries(t.Root).Select(Path.GetFileName));
        Assert.True(fs.Exists("/srv/x"));
    }

    [Fact]
    public async Task Move_KeepsTheSource_WhenTheCopyIsShort()
    {
        using var t = new TempTree();
        var fs = new FakeRemoteFs().File("/srv/x", 100).ReportSize("/srv/x", 5000); // the listing promised more than arrived
        var r = await Run(TransferKind.Move, [$"{Me}/srv/x"], t.Root, Open(fs));
        Assert.Single(r.Result.Failures);
        Assert.True(fs.Exists("/srv/x"));
        Assert.False(File.Exists(Path.Combine(t.Root, "x")));
    }

    [Fact]
    public async Task AnExistingPartNamedFile_IsNeverTouched()
    {
        using var t = new TempTree();
        string mine = t.File("x.binderpart", 7);
        var fs = new FakeRemoteFs().File("/srv/x", 3).File("/dst/y.binderpart", 9).Folder("/dst");
        await Run(TransferKind.Copy, [$"{Me}/srv/x"], t.Root, Open(fs));
        Assert.Equal(7, new FileInfo(mine).Length);
        Assert.Equal(3, new FileInfo(Path.Combine(t.Root, "x")).Length);
        string up = t.File("y", 4);
        await Run(TransferKind.Copy, [up], $"{Me}/dst", Open(fs));
        Assert.Equal(9, fs.Data("/dst/y.binderpart").Length);
        Assert.Equal(4, fs.Data("/dst/y").Length);
    }

    [Fact]
    public async Task ASelectedLinkToAFolder_IsNotFollowed()
    {
        using var t = new TempTree();
        var fs = new FakeRemoteFs().File("/elsewhere/secret", 3).Link("/srv/loop", "/elsewhere");
        var r = await Run(TransferKind.Copy, [$"{Me}/srv/loop"], t.Root, Open(fs));
        Assert.Empty(Directory.GetFileSystemEntries(t.Root));
        Assert.Contains("link", Assert.Single(r.Result.Failures).Message);
    }

    [Fact] // #17: uploads use the library's pipelined upload (3.6x faster than writing a stream)
    public async Task Uploads_UseThePipelinedUpload_WithProgress()
    {
        using var t = new TempTree();
        string file = t.File("big.bin", 2_500_000);
        var fs = new FakeRemoteFs().Folder("/up");
        var rec = new Recorder();
        await Run(TransferKind.Copy, [file], $"{Me}/up", Open(fs), progress: rec);
        Assert.Contains(fs.Calls, c => c == "upload /up/big.bin.binderpart");
        Assert.DoesNotContain(fs.Calls, c => c == "create /up/big.bin.binderpart");
        Assert.Equal(File.ReadAllBytes(file), fs.Data("/up/big.bin"));
        Assert.Contains(rec.Reports, p => p.DoneWork is > 0 and < 2_500_000);
    }

    [Fact]
    public async Task Progress_ReportsBytesAndItems()
    {
        using var t = new TempTree();
        var fs = new FakeRemoteFs().File("/srv/a", 2_500_000).File("/srv/b", 10);
        var rec = new Recorder();
        await Run(TransferKind.Copy, [$"{Me}/srv/a", $"{Me}/srv/b"], t.Root, Open(fs), progress: rec);
        Assert.All(rec.Reports, p => { Assert.Equal(2_500_010, p.TotalWork); Assert.Equal(2, p.TotalItems); });
        Assert.True(rec.Reports.Count >= 3);
        Assert.Equal((2_500_010L, 2), (rec.Reports[^1].DoneWork, rec.Reports[^1].DoneItems));
        Assert.Contains(rec.Reports, p => p.CurrentName == "a");
    }
}
