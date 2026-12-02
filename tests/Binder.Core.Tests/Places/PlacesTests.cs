using System.Diagnostics;
using Binder.Core.Model;
using Binder.Core.Places;
using Binder.Core.Shell;

namespace Binder.Core.Tests.Places;

public class PlacesTests
{
    private static readonly ShellWorkers sta = new(1);

    [Fact]
    public void Shared_ReturnsWithoutError() => Assert.Equal(ReadStatus.Ok, NetworkPlaces.ReadShared().Status);

    [Fact]
    public void Network_ReturnsWithoutError() => Assert.Equal(ReadStatus.Ok, NetworkPlaces.Read().Status);

    [Fact]
    public async Task Shares_UnknownServer_ReturnsError()
    {
        var sw = Stopwatch.StartNew();
        var r = await NetworkPlaces.ReadServerAsync(@"\\binder-no-such-host", default);
        Assert.Equal(ReadStatus.Error, r.Status);
        Assert.Contains("binder-no-such-host", r.Message);
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(10), $"{sw.Elapsed}");
    }

    [Fact]
    public async Task Recents_ResolvesShortcut()
    {
        using var t = new TempTree();
        string target = t.File(@"docs\report.txt", 4);
        string recent = t.Dir("Recent");
        await sta.RunAsync(() => { RecentsReader.CreateShortcut(Path.Combine(recent, "report.txt.lnk"), target); return 0; });
        var r = await sta.RunAsync(() => RecentsReader.Read(recent, 50));
        var hit = Assert.Single(r.Entries);
        Assert.Equal(target, hit.Path, ignoreCase: true);
        Assert.Equal($"In {Path.GetDirectoryName(target)}", hit.Detail);
    }

    [Fact]
    public async Task Recents_MissingTarget_Skipped()
    {
        using var t = new TempTree();
        string target = t.File("gone.txt");
        string recent = t.Dir("Recent");
        await sta.RunAsync(() => { RecentsReader.CreateShortcut(Path.Combine(recent, "gone.txt.lnk"), target); return 0; });
        File.Delete(target);
        Assert.Empty((await sta.RunAsync(() => RecentsReader.Read(recent, 50))).Entries);
    }

    [Fact]
    public async Task LocationReader_ReadsVirtualPlaces()
    {
        var reader = new LocationReader(new FolderReader(new KindProvider()));
        foreach (var place in new[] { Location.Recents, Location.Shared, Location.Network })
            Assert.Equal(ReadStatus.Ok, (await reader.ReadAsync(place, false, default)).Status);
    }
}
