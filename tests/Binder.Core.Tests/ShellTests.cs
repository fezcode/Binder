using Binder.Core.Shell;

namespace Binder.Core.Tests;

public class ShellTests
{
    [Fact]
    public void Kind_TextFileHasShellTypeName()
    {
        string kind = new KindProvider().KindOf("notes.txt", false);
        Assert.False(string.IsNullOrWhiteSpace(kind));
        Assert.NotEqual("File", kind);
    }

    [Fact]
    public void Kind_Folder() => Assert.Equal("Folder", new KindProvider().KindOf("PROJ-400", true));

    [Fact]
    public void Icon_ReturnsNonEmptyBitmap()
    {
        using var t = new TempTree();
        string f = t.File("monitor.json", 10);
        var icon = new IconProvider().Get(f, false, 32);
        Assert.Equal(32, icon.Width);
        Assert.Equal(32, icon.Height);
        Assert.Equal(32 * 32 * 4, icon.Bgra.Length);
        Assert.Contains(icon.Bgra, b => b != 0);
    }

    [Fact]
    public void Icon_SameExtensionIsCached()
    {
        using var t = new TempTree();
        var icons = new IconProvider();
        var a = icons.Get(t.File("a.txt"), false, 16);
        var b = icons.Get(t.File("b.txt"), false, 16);
        Assert.Same(a, b);
    }

    [Fact]
    public void Icon_PlainFolderIsNotBlank()
    {
        using var t = new TempTree();
        var icon = new IconProvider().Get(t.Dir("plain"), true, 16);
        Assert.Contains(icon.Bgra, b => b != 0);
        Assert.True(Enumerable.Range(0, 16 * 16).Any(i => icon.Bgra[i * 4 + 3] != 0), "icon is fully transparent");
    }

    [Fact]
    public async Task Icon_ManyParallelFirstRequestsAllVisible()
    {
        using var t = new TempTree();
        var dirs = Enumerable.Range(0, 64).Select(i => t.Dir("p" + i)).ToList();
        for (int round = 0; round < 6; round++)
        {
            var icons = new IconProvider(); // fresh cache each round: the first, racing requests matter
            var results = await Task.WhenAll(dirs.Select(d => Task.Run(() => icons.Get(d, true, 16)))
                .Concat(new[] { Task.Run(() => icons.Get(Path.GetPathRoot(Environment.SystemDirectory)!, true, 16)) }));
            Assert.All(results, r => Assert.True(Enumerable.Range(0, 256).Any(i => r.Bgra[i * 4 + 3] != 0), $"round {round}: transparent icon"));
        }
    }

    [Fact]
    public void Icon_DriveRootIsVisible()
    {
        string sys = Path.GetPathRoot(Environment.SystemDirectory)!;
        var icon = new IconProvider().Get(sys, true, 16);
        Assert.True(Enumerable.Range(0, 16 * 16).Any(i => icon.Bgra[i * 4 + 3] != 0), "drive icon is fully transparent");
    }

    [Fact]
    public void Icon_AlphaIsPremultiplied()
    {
        using var t = new TempTree();
        var icons = new IconProvider();
        foreach (var icon in new[] { icons.Get(t.Dir("p"), true, 16), icons.Get(t.File("a.txt"), false, 16), icons.Get(t.File("b.md"), false, 32) })
            for (int i = 0; i < icon.Bgra.Length; i += 4)
            {
                byte a = icon.Bgra[i + 3];
                Assert.True(icon.Bgra[i] <= a && icon.Bgra[i + 1] <= a && icon.Bgra[i + 2] <= a, $"pixel {i / 4} not premultiplied");
            }
    }

    [Fact]
    public async Task Icon_PlainFolderNotBlankUnderConcurrency()
    {
        using var t = new TempTree();
        var icons = new IconProvider();
        var dirs = Enumerable.Range(0, 8).Select(i => t.Dir("d" + i)).ToList();
        var results = await Task.WhenAll(dirs.Select(d => Task.Run(() => icons.Get(d, true, 16))));
        Assert.All(results, r => Assert.Contains(r.Bgra, b => b != 0));
    }

    [Fact]
    public void Icon_PlainFoldersShareOneEntry()
    {
        using var t = new TempTree();
        var icons = new IconProvider();
        Assert.Same(icons.Get(t.Dir("x"), true, 16), icons.Get(t.Dir("y"), true, 16));
    }
}
