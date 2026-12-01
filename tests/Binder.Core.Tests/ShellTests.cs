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
    public void Icon_PlainFoldersShareOneEntry()
    {
        using var t = new TempTree();
        var icons = new IconProvider();
        Assert.Same(icons.Get(t.Dir("x"), true, 16), icons.Get(t.Dir("y"), true, 16));
    }
}
