using System.Runtime.InteropServices;
using Binder.Core.Polish;

namespace Binder.Background;

/// <summary>
/// Low-level keyboard hook (background mode only): Win+E opens a Binder window instead of File Explorer.
/// The E press is swallowed and a dummy key is tapped so releasing Win doesn't open the Start menu.
/// </summary>
internal sealed class WinEHook : IDisposable
{
    private const int WH_KEYBOARD_LL = 13, WM_KEYDOWN = 0x100, WM_KEYUP = 0x101, WM_SYSKEYDOWN = 0x104, WM_SYSKEYUP = 0x105;
    private const uint LLKHF_INJECTED = 0x10;
    private const int VK_LWIN = 0x5B, VK_RWIN = 0x5C, VK_SHIFT = 0x10, VK_CONTROL = 0x11, VK_MENU = 0x12;

    private readonly HookProc proc; // kept alive while hooked
    private readonly Action onWinE;
    private nint hook;
    private bool swallowingUp;

    public WinEHook(Action onWinE)
    {
        this.onWinE = onWinE;
        proc = Callback;
        hook = SetWindowsHookEx(WH_KEYBOARD_LL, proc, GetModuleHandle(null), 0);
    }

    public bool Installed => hook != 0;

    private nint Callback(int code, nint wParam, nint lParam)
    {
        if (code >= 0)
        {
            var info = Marshal.PtrToStructure<KBDLLHOOKSTRUCT>(lParam);
            int msg = (int)wParam;
            bool down = msg is WM_KEYDOWN or WM_SYSKEYDOWN, up = msg is WM_KEYUP or WM_SYSKEYUP;
            if (up && swallowingUp && info.vkCode == 0x45) { swallowingUp = false; return 1; }
            if (down && WinEKey.Matches((int)info.vkCode, (info.flags & LLKHF_INJECTED) != 0,
                    Pressed(VK_LWIN) || Pressed(VK_RWIN), Pressed(VK_SHIFT) || Pressed(VK_CONTROL) || Pressed(VK_MENU)))
            {
                swallowingUp = true;
                WinEKey.TapDummy();
                onWinE();
                return 1;
            }
        }
        return CallNextHookEx(hook, code, wParam, lParam);
    }

    private static bool Pressed(int vk) => (GetAsyncKeyState(vk) & 0x8000) != 0;

    public void Dispose()
    {
        if (hook != 0) { UnhookWindowsHookEx(hook); hook = 0; }
    }

    private delegate nint HookProc(int code, nint wParam, nint lParam);

    [StructLayout(LayoutKind.Sequential)]
    private struct KBDLLHOOKSTRUCT { public uint vkCode, scanCode, flags, time; public nint dwExtraInfo; }

    [DllImport("user32.dll", SetLastError = true)] private static extern nint SetWindowsHookEx(int id, HookProc proc, nint module, uint thread);
    [DllImport("user32.dll")] private static extern bool UnhookWindowsHookEx(nint hook);
    [DllImport("user32.dll")] private static extern nint CallNextHookEx(nint hook, int code, nint wParam, nint lParam);
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int vk);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern nint GetModuleHandle(string? name);
}
