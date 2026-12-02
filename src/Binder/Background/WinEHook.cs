using System.Runtime.InteropServices;
using Binder.Core.Polish;

namespace Binder.Background;

/// <summary>
/// Low-level keyboard hook (background mode only): Win+E opens a Binder window instead of File Explorer.
/// The E press (and its repeats and release) is swallowed and a dummy key is tapped so releasing Win doesn't open
/// the Start menu. The hook lives on its own thread with its own message loop, so a busy UI thread can never
/// delay keystrokes system-wide or get the hook removed by Windows' hook timeout.
/// </summary>
internal sealed class WinEHook : IDisposable
{
    private const int WH_KEYBOARD_LL = 13, WM_KEYDOWN = 0x100, WM_KEYUP = 0x101, WM_SYSKEYDOWN = 0x104, WM_SYSKEYUP = 0x105, WM_QUIT = 0x12;
    private const uint LLKHF_INJECTED = 0x10;
    private const int VK_E = 0x45, VK_LWIN = 0x5B, VK_RWIN = 0x5C, VK_SHIFT = 0x10, VK_CONTROL = 0x11, VK_MENU = 0x12;

    private readonly HookProc proc; // kept alive while hooked
    private readonly Action onWinE; // called on the hook thread: must only post work elsewhere
    private readonly Thread thread;
    private uint threadId;
    private nint hook;
    private bool swallowing; // between a taken-over E press and its release
    // Test seam: lets an automated (injected) Win+E through, so the hook can be checked without a person at the keyboard.
    private static readonly bool AcceptInjected = Environment.GetEnvironmentVariable("BINDER_TEST_INJECTED_WINE") == "1";

    public WinEHook(Action onWinE)
    {
        this.onWinE = onWinE;
        proc = Callback;
        using var ready = new ManualResetEventSlim();
        thread = new Thread(() =>
        {
            threadId = GetCurrentThreadId();
            hook = SetWindowsHookEx(WH_KEYBOARD_LL, proc, GetModuleHandle(null), 0);
            ready.Set();
            while (GetMessage(out var msg, 0, 0, 0) > 0) { TranslateMessage(ref msg); DispatchMessage(ref msg); }
            if (hook != 0) { UnhookWindowsHookEx(hook); hook = 0; }
        }) { IsBackground = true, Name = "Binder Win+E hook" };
        thread.Start();
        ready.Wait();
    }

    public bool Installed => hook != 0;

    private nint Callback(int code, nint wParam, nint lParam)
    {
        if (code >= 0)
        {
            var info = Marshal.PtrToStructure<KBDLLHOOKSTRUCT>(lParam);
            int msg = (int)wParam;
            bool down = msg is WM_KEYDOWN or WM_SYSKEYDOWN, up = msg is WM_KEYUP or WM_SYSKEYUP;
            bool injected = (info.flags & LLKHF_INJECTED) != 0 && !(AcceptInjected && info.vkCode == VK_E);
            if (swallowing && !injected && info.vkCode == VK_E)
            {
                if (up) swallowing = false;
                return 1; // auto-repeats and the release of the E we took over
            }
            if (up && info.vkCode is VK_LWIN or VK_RWIN) swallowing = false;
            if (down && WinEKey.Matches((int)info.vkCode, injected,
                    Pressed(VK_LWIN) || Pressed(VK_RWIN), Pressed(VK_SHIFT) || Pressed(VK_CONTROL) || Pressed(VK_MENU)))
            {
                swallowing = true;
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
        if (threadId != 0) PostThreadMessage(threadId, WM_QUIT, 0, 0);
        thread.Join(TimeSpan.FromSeconds(2));
    }

    private delegate nint HookProc(int code, nint wParam, nint lParam);

    [StructLayout(LayoutKind.Sequential)]
    private struct KBDLLHOOKSTRUCT { public uint vkCode, scanCode, flags, time; public nint dwExtraInfo; }

    [StructLayout(LayoutKind.Sequential)]
    private struct MSG { public nint hwnd; public uint message; public nint wParam, lParam; public uint time; public int x, y; }

    [DllImport("user32.dll", SetLastError = true)] private static extern nint SetWindowsHookEx(int id, HookProc proc, nint module, uint thread);
    [DllImport("user32.dll")] private static extern bool UnhookWindowsHookEx(nint hook);
    [DllImport("user32.dll")] private static extern nint CallNextHookEx(nint hook, int code, nint wParam, nint lParam);
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int vk);
    [DllImport("user32.dll")] private static extern int GetMessage(out MSG msg, nint hwnd, uint min, uint max);
    [DllImport("user32.dll")] private static extern bool TranslateMessage(ref MSG msg);
    [DllImport("user32.dll")] private static extern nint DispatchMessage(ref MSG msg);
    [DllImport("user32.dll")] private static extern bool PostThreadMessage(uint thread, uint msg, nint wParam, nint lParam);
    [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern nint GetModuleHandle(string? name);
}
