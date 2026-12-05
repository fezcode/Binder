using Binder.Core.Shell;

namespace Binder.Core.Tests.Shell;

public class DriveEjectTests
{
    [Theory]
    [InlineData(@"Q:\")]          // no such drive here
    [InlineData(@"C:\Windows")]   // not a drive root
    [InlineData("")]
    public async Task NotAnEjectableRoot_ReturnsFalse_WithoutAsking(string root) =>
        Assert.False(await DriveEject.EjectAsync(root, TimeSpan.FromMilliseconds(100)));
}
