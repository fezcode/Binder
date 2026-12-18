using Binder.Core.Shell;

namespace Binder.Core.Tests;

public class LockedWindowInputTests
{
    private static nint SetCursor(int hit, int mouse) => (nint)((mouse << 16) | (hit & 0xFFFF));

    [Fact]
    public void AClickOnTheDisabledWindow_Counts()
    {
        Assert.True(LockedWindowInput.IsAttempt(0x20, 0, SetCursor(-2, 0x201)));
        Assert.True(LockedWindowInput.IsAttempt(0x20, 0, SetCursor(-2, 0x204)));
    }

    [Fact]
    public void MovingThePointerOrAnEnabledHit_DoesNot()
    {
        Assert.False(LockedWindowInput.IsAttempt(0x20, 0, SetCursor(-2, 0x200))); // WM_MOUSEMOVE
        Assert.False(LockedWindowInput.IsAttempt(0x20, 0, SetCursor(1, 0x201)));  // HTCLIENT: not disabled
        Assert.False(LockedWindowInput.IsAttempt(0x0F, 0, 0));
    }

    [Fact]
    public void ActivatingCounts_DeactivatingDoesNot()
    {
        Assert.True(LockedWindowInput.IsAttempt(0x06, 1, 0));
        Assert.True(LockedWindowInput.IsAttempt(0x06, 2, 0));
        Assert.False(LockedWindowInput.IsAttempt(0x06, 0, 0));
    }
}
