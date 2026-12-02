using Binder.Core.Polish;

namespace Binder.Core.Tests.Polish;

public class WinEKeyTests
{
    [Fact] public void WinE_Matches() => Assert.True(WinEKey.Matches(0x45, injected: false, winDown: true, otherModifiers: false));
    [Fact] public void PlainE_DoesNotMatch() => Assert.False(WinEKey.Matches(0x45, injected: false, winDown: false, otherModifiers: false));
    [Fact] public void InjectedKeys_AreIgnored() => Assert.False(WinEKey.Matches(0x45, injected: true, winDown: true, otherModifiers: false));
    [Fact] public void WinShiftE_IsLeftAlone() => Assert.False(WinEKey.Matches(0x45, injected: false, winDown: true, otherModifiers: true));
    [Fact] public void OtherWinShortcuts_AreLeftAlone() => Assert.False(WinEKey.Matches(0x44, injected: false, winDown: true, otherModifiers: false));
    [Fact] public void DummyKey_IsUnassigned() => Assert.Equal(0xE8, WinEKey.DummyKey);
}
