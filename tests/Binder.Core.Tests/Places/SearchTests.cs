using System.Diagnostics;
using Binder.Core.Places;

namespace Binder.Core.Tests.Places;

public class SearchTests
{
    private static async Task<(List<string> Names, string Source)> Collect(string folder, string q)
    {
        var names = new List<string>();
        string source = "";
        await foreach (var batch in FileSearch.RunAsync(folder, q, showHidden: false, default))
        {
            names.AddRange(batch.Hits.Select(h => h.Name));
            source = batch.Source;
        }
        return (names, source);
    }

    [Fact]
    public async Task Scan_FindsNestedMatches()
    {
        using var t = new TempTree();
        t.File("report.txt"); t.File(@"a\Q3 report.pdf"); t.File(@"a\b\c\old-report.md"); t.File(@"a\notes.txt"); t.Dir(@"a\reports-archive");
        var (names, _) = await Collect(t.Root, "report");
        Assert.Equal(["old-report.md", "Q3 report.pdf", "report.txt", "reports-archive"], names.Order(StringComparer.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Scan_IsCaseInsensitive()
    {
        using var t = new TempTree();
        t.File("ReadMe.MD");
        Assert.Single((await Collect(t.Root, "readme")).Names);
    }

    [Fact]
    public async Task Search_FallsBackWhenNotIndexed()
    {
        using var t = new TempTree();
        t.File("findme.txt");
        Assert.False(FileSearch.IsIndexed(t.Root));
        var (names, source) = await Collect(t.Root, "findme");
        Assert.Equal("scan", source);
        Assert.Single(names);
    }

    [Fact]
    public async Task Search_HitsCarryTheirFolder()
    {
        using var t = new TempTree();
        t.File(@"x\y\target.txt");
        await foreach (var batch in FileSearch.RunAsync(t.Root, "target", false, default))
            foreach (var hit in batch.Hits)
                Assert.Equal($"In {Path.Combine(t.Root, "x", "y")}", hit.Detail);
    }

    [Fact]
    public async Task Scan_Cancelled_StopsPromptly()
    {
        using var cts = new CancellationTokenSource();
        var sw = Stopwatch.StartNew();
        try
        {
            await foreach (var batch in FileSearch.RunAsync(@"C:\Windows", "e", false, cts.Token))
            {
                cts.Cancel(); // after the first batch
            }
        }
        catch (OperationCanceledException) { }
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(5), $"{sw.Elapsed}");
    }
}
