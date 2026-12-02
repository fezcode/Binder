using Binder.Core.Shell;

namespace Binder.Core.Polish;

/// <summary>
/// Which key presses the background Win+E hook takes over. Win+E alone (not injected, no Ctrl/Alt/Shift) opens a
/// Binder window; everything else passes through untouched.
/// </summary>
public static class WinEKey
{
    private const int VK_E = 0x45;

    /// <summary>An unassigned virtual key, tapped while Win is still down so releasing Win doesn't open Start.</summary>
    public const ushort DummyKey = 0xE8;

    public static bool Matches(int vk, bool injected, bool winDown, bool otherModifiers) =>
        vk == VK_E && !injected && winDown && !otherModifiers;

    /// <summary>Taps <see cref="DummyKey"/> (down and up).</summary>
    public static bool TapDummy() => SnapLayouts.Tap(DummyKey);
}
