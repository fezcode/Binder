using Binder.Core.Shell;

namespace Binder.Core.Tests.Shell;

public class LauncherTests
{
    [Fact]
    public void DefaultAppName_ForText_IsSomething() =>
        Assert.False(string.IsNullOrWhiteSpace(Launcher.DefaultAppName(@"C:\x\notes.txt")));

    [Fact]
    public void DefaultAppName_NoExtensionOrUnknown_IsNull()
    {
        Assert.Null(Launcher.DefaultAppName(@"C:\x\README"));
        Assert.Null(Launcher.DefaultAppName(@"C:\x\a.binder-no-such-type-xyz"));
    }
}
