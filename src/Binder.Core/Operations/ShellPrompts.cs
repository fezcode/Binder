using System.Runtime.InteropServices;
using System.Text;

namespace Binder.Core.Operations;

/// <summary>
/// Finds a question Windows itself is asking in this process while a file operation runs (a clash that appeared
/// mid-copy, "too big for the Recycle Bin"…). Such a prompt can open behind the Binder window, and the operation
/// then waits for an answer nobody sees.
/// </summary>
public static class ShellPrompts
{
    /// <summary>A visible Windows dialog (classic dialog or the copy engine's status window) of this process, or 0.</summary>
    public static nint Find()
    {
        uint me = (uint)Environment.ProcessId;
        nint found = 0;
        var name = new StringBuilder(64);
        EnumWindows((hwnd, _) =>
        {
            GetWindowThreadProcessId(hwnd, out uint pid);
            if (pid != me || !IsWindowVisible(hwnd) || !IsWindowEnabled(hwnd)) return true;
            name.Clear();
            GetClassName(hwnd, name, name.Capacity);
            string cls = name.ToString();
            if (cls != "#32770" && cls != "OperationStatusWindow") return true;
            found = hwnd;
            return false;
        }, 0);
        return found;
    }

    /// <summary>Puts the prompt in front of the user.</summary>
    public static void Raise(nint prompt)
    {
        if (prompt == 0) return;
        if (IsIconic(prompt)) ShowWindow(prompt, 9 /* SW_RESTORE */);
        SetForegroundWindow(prompt);
    }

    private delegate bool EnumProc(nint hwnd, nint state);
    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumProc callback, nint state);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint hwnd, out uint pid);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint hwnd);
    [DllImport("user32.dll")] private static extern bool IsWindowEnabled(nint hwnd);
    [DllImport("user32.dll")] private static extern bool IsIconic(nint hwnd);
    [DllImport("user32.dll")] private static extern bool ShowWindow(nint hwnd, int command);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(nint hwnd);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(nint hwnd, StringBuilder name, int max);
}
