using Binder.Core.Operations;
using Binder.Core.Shell;

namespace Binder.Core.Tests.Operations;

public class NativeContextMenuTests
{
    private static readonly ShellWorkers sta = new(1);

    [Fact]
    public async Task Menu_ForFile_HasItems()
    {
        using var t = new TempTree();
        string a = t.File("a.txt", 3);
        int count = await sta.RunAsync(() =>
        {
            using var menu = NativeContextMenu.Create([a]);
            return menu?.ItemCount ?? -1;
        });
        Assert.True(count > 3, $"count={count}");
    }

    [Fact]
    public async Task Menu_ForSeveralFilesInOneFolder_HasItems()
    {
        using var t = new TempTree();
        string a = t.File("a.txt"), b = t.File("b.txt");
        int count = await sta.RunAsync(() => { using var m = NativeContextMenu.Create([a, b]); return m?.ItemCount ?? -1; });
        Assert.True(count > 3, $"count={count}");
    }

    [Fact]
    public async Task Menu_ForFolderBackground_HasItems()
    {
        using var t = new TempTree();
        int count = await sta.RunAsync(() => { using var m = NativeContextMenu.CreateForBackground(t.Root); return m?.ItemCount ?? -1; });
        Assert.True(count > 0, $"count={count}");
    }

    [Fact]
    public async Task Menu_MixedFolders_ReturnsNull()
    {
        using var t = new TempTree();
        string a = t.File(@"x\a.txt"), b = t.File(@"y\b.txt");
        Assert.True(await sta.RunAsync(() => NativeContextMenu.Create([a, b]) is null));
    }
}
