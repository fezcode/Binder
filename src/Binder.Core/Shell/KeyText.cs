using System.Runtime.InteropServices;

namespace Binder.Core.Shell;

/// <summary>
/// The character a key press types in the current keyboard layout (with Shift and AltGr as they are now), for
/// type-to-select. WinUI's CharacterReceived isn't raised while some elements have focus (the list's own scroll
/// area, for one), so Binder reads the key press instead.
/// </summary>
public static class KeyText
{
    /// <summary>The character, or null for keys that type nothing (arrows, F-keys, dead keys, Ctrl combinations).</summary>
    public static char? Of(uint virtualKey)
    {
        var state = new byte[256];
        if (!GetKeyboardState(state)) return null;
        state[0x11] = 0; // Ctrl: shortcuts are handled elsewhere, and Ctrl+letter would give a control character
        var buffer = new char[4];
        // Flag 4: leave the keyboard's dead-key state alone, so the next real character still combines correctly.
        int n = ToUnicodeEx(virtualKey, MapVirtualKeyW(virtualKey, 0), state, buffer, buffer.Length, 4, GetKeyboardLayout(0));
        if (n != 1 || char.IsControl(buffer[0])) return null;
        return buffer[0];
    }

    [DllImport("user32.dll")] private static extern bool GetKeyboardState(byte[] state);
    [DllImport("user32.dll")] private static extern uint MapVirtualKeyW(uint code, uint mapType);
    [DllImport("user32.dll")] private static extern nint GetKeyboardLayout(uint thread);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int ToUnicodeEx(uint virtualKey, uint scanCode, byte[] state, [Out] char[] buffer, int size, uint flags, nint layout);
}
