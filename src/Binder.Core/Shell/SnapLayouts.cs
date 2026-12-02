using System.Runtime.InteropServices;

namespace Binder.Core.Shell;

/// <summary>
/// Opens the Windows 11 snap layouts flyout for a window by sending Win+Z — only when that window is in the
/// foreground, so the flyout never targets another app.
/// </summary>
public static class SnapLayouts
{
    // INPUT is a type tag plus a union whose largest member (MOUSEINPUT) is 32 bytes on x64:
    // 40 bytes in total. SendInput rejects any other size, so the union is laid out explicitly.
    [StructLayout(LayoutKind.Sequential)]
    private struct INPUT { public uint type; public InputUnion u; }

    [StructLayout(LayoutKind.Explicit)]
    private struct InputUnion
    {
        [FieldOffset(0)] public MOUSEINPUT mi;
        [FieldOffset(0)] public KEYBDINPUT ki;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MOUSEINPUT { public int dx, dy; public uint mouseData, dwFlags, time; public nint dwExtraInfo; }

    [StructLayout(LayoutKind.Sequential)]
    private struct KEYBDINPUT { public ushort wVk, wScan; public uint dwFlags, time; public nint dwExtraInfo; }

    [DllImport("user32.dll", SetLastError = true)] private static extern uint SendInput(uint count, INPUT[] inputs, int size);
    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();

    private const ushort VK_LWIN = 0x5B, VK_Z = 0x5A;
    private const uint INPUT_KEYBOARD = 1, KEYEVENTF_KEYUP = 0x2;

    /// <summary>Size passed to SendInput (exposed for a regression test).</summary>
    public static int InputSize => Marshal.SizeOf<INPUT>();

    /// <summary>Presses and releases one key (used by the Win+E hook's dummy key).</summary>
    internal static bool Tap(ushort vk)
    {
        var inputs = new[]
        {
            new INPUT { type = INPUT_KEYBOARD, u = new InputUnion { ki = new KEYBDINPUT { wVk = vk } } },
            new INPUT { type = INPUT_KEYBOARD, u = new InputUnion { ki = new KEYBDINPUT { wVk = vk, dwFlags = KEYEVENTF_KEYUP } } },
        };
        return SendInput((uint)inputs.Length, inputs, InputSize) == inputs.Length;
    }

    /// <returns>True if the shortcut was sent.</returns>
    public static bool Show(nint window)
    {
        if (GetForegroundWindow() != window) return false;
        static INPUT Key(ushort vk, bool up) =>
            new() { type = INPUT_KEYBOARD, u = new InputUnion { ki = new KEYBDINPUT { wVk = vk, dwFlags = up ? KEYEVENTF_KEYUP : 0 } } };
        var inputs = new[] { Key(VK_LWIN, false), Key(VK_Z, false), Key(VK_Z, true), Key(VK_LWIN, true) };
        return SendInput((uint)inputs.Length, inputs, InputSize) == inputs.Length;
    }
}
