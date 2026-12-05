using Binder.Core.Shell;

namespace Binder.Core.Tests.Shell;

public class OverlayTests
{
    [Fact]
    public async Task PlainFile_HasNoOverlay()
    {
        using var t = new TempTree();
        string f = t.File("plain.txt");
        Assert.Null(await IconProvider.GetWithOverlayAsync(f, false));
    }

    [Fact]
    public async Task MissingFile_HasNoOverlay() =>
        Assert.Null(await IconProvider.GetWithOverlayAsync(@"Q:\nope\gone.txt", false));
}
