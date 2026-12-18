namespace Binder.Core.Shell;

/// <summary>Window messages that mean "the user tried to use a window a modal has locked (disabled)".</summary>
public static class LockedWindowInput
{
    public const uint WM_ACTIVATE = 0x0006, WM_SETCURSOR = 0x0020;
    private const int HTERROR = -2;

    /// <summary>A click on a disabled window arrives as WM_SETCURSOR with HTERROR and the button-down message in the
    /// high word; activating it from the taskbar or Alt+Tab is a WM_ACTIVATE that isn't WA_INACTIVE.</summary>
    public static bool IsAttempt(uint msg, nint wParam, nint lParam)
    {
        if (msg == WM_ACTIVATE) return (wParam & 0xFFFF) != 0;
        if (msg != WM_SETCURSOR) return false;
        int hit = (short)(lParam & 0xFFFF), mouse = (int)((lParam >> 16) & 0xFFFF);
        return hit == HTERROR && mouse is 0x0201 or 0x0204 or 0x0207; // left, right, middle button down
    }
}
