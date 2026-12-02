using System.Runtime.InteropServices;

namespace Binder.Background;

/// <summary>
/// The notification-area icon shown in background mode: click opens a window; right-click shows
/// New Window / Settings… / Quit Binder. Backed by a hidden Win32 window on the UI thread.
/// </summary>
internal sealed class TrayIcon : IDisposable
{
    private const int WM_APP_TRAY = 0x8001, WM_LBUTTONUP = 0x0202, WM_RBUTTONUP = 0x0205, WM_COMMAND = 0x0111;
    private const uint NIM_ADD = 0, NIM_DELETE = 2, NIF_MESSAGE = 1, NIF_ICON = 2, NIF_TIP = 4;
    private const uint MF_STRING = 0, MF_SEPARATOR = 0x800, TPM_RIGHTBUTTON = 2, TPM_RETURNCMD = 0x100;
    private const int CmdNew = 1, CmdSettings = 2, CmdQuit = 3;

    private readonly Action onNew, onSettings, onQuit;
    private readonly WndProc proc; // kept alive: the native window calls it
    private readonly nint hwnd, icon, instance;
    private readonly string className;
    private readonly uint taskbarCreated;
    private bool added;

    public TrayIcon(Action onNew, Action onSettings, Action onQuit)
    {
        this.onNew = onNew;
        this.onSettings = onSettings;
        this.onQuit = onQuit;
        proc = Proc;
        // A fresh class per instance (unregistered in Dispose): a reused class would call a collected delegate.
        className = "BinderTray" + Environment.ProcessId + "." + Guid.NewGuid().ToString("N");
        instance = GetModuleHandle(null);
        var wc = new WNDCLASS { lpfnWndProc = Marshal.GetFunctionPointerForDelegate(proc), hInstance = instance, lpszClassName = className };
        RegisterClass(ref wc);
        hwnd = CreateWindowEx(0, className, "Binder", 0, 0, 0, 0, 0, 0, 0, wc.hInstance, 0);
        icon = LoadImage(0, Path.Combine(AppContext.BaseDirectory, "Assets", "Binder.ico"), 1 /*IMAGE_ICON*/, 16, 16, 0x10 /*LR_LOADFROMFILE*/);
        taskbarCreated = RegisterWindowMessage("TaskbarCreated");
        Add();
    }

    private void Add()
    {
        var data = Data();
        data.uFlags = NIF_MESSAGE | NIF_ICON | NIF_TIP;
        added = Shell_NotifyIcon(NIM_ADD, ref data);
    }

    private NOTIFYICONDATA Data() => new()
    {
        cbSize = (uint)Marshal.SizeOf<NOTIFYICONDATA>(),
        hWnd = hwnd,
        uID = 1,
        uCallbackMessage = WM_APP_TRAY,
        hIcon = icon,
        szTip = "Binder",
    };

    private nint Proc(nint h, uint msg, nint wParam, nint lParam)
    {
        if (msg == WM_APP_TRAY)
        {
            int ev = (int)(lParam & 0xFFFF);
            if (ev == WM_LBUTTONUP) onNew();
            else if (ev == WM_RBUTTONUP) ShowMenu();
            return 0;
        }
        if (msg == taskbarCreated && taskbarCreated != 0) { Add(); return 0; } // Explorer restarted
        return DefWindowProc(h, msg, wParam, lParam);
    }

    private void ShowMenu()
    {
        nint menu = CreatePopupMenu();
        AppendMenu(menu, MF_STRING, CmdNew, "New Window");
        AppendMenu(menu, MF_STRING, CmdSettings, "Settings…");
        AppendMenu(menu, MF_SEPARATOR, 0, null);
        AppendMenu(menu, MF_STRING, CmdQuit, "Quit Binder");
        GetCursorPos(out var pt);
        SetForegroundWindow(hwnd); // so the menu closes when clicking elsewhere
        int cmd = TrackPopupMenu(menu, TPM_RIGHTBUTTON | TPM_RETURNCMD, pt.X, pt.Y, 0, hwnd, 0);
        DestroyMenu(menu);
        switch (cmd)
        {
            case CmdNew: onNew(); break;
            case CmdSettings: onSettings(); break;
            case CmdQuit: onQuit(); break;
        }
    }

    public void Dispose()
    {
        if (added) { var data = Data(); Shell_NotifyIcon(NIM_DELETE, ref data); added = false; }
        if (hwnd != 0) DestroyWindow(hwnd);
        UnregisterClass(className, instance);
        if (icon != 0) DestroyIcon(icon);
    }

    private delegate nint WndProc(nint hwnd, uint msg, nint wParam, nint lParam);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WNDCLASS
    {
        public uint style; public nint lpfnWndProc; public int cbClsExtra, cbWndExtra; public nint hInstance, hIcon, hCursor, hbrBackground;
        public string? lpszMenuName; public string lpszClassName;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NOTIFYICONDATA
    {
        public uint cbSize; public nint hWnd; public uint uID, uFlags, uCallbackMessage; public nint hIcon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string szTip;
        public uint dwState, dwStateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string szInfo;
        public uint uVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string szInfoTitle;
        public uint dwInfoFlags; public Guid guidItem; public nint hBalloonIcon;
    }

    [StructLayout(LayoutKind.Sequential)] private struct POINT { public int X, Y; }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern ushort RegisterClass(ref WNDCLASS wc);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern nint CreateWindowEx(uint ex, string cls, string name, uint style, int x, int y, int w, int h, nint parent, nint menu, nint inst, nint param);
    [DllImport("user32.dll")] private static extern bool DestroyWindow(nint hwnd);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool UnregisterClass(string cls, nint inst);
    [DllImport("user32.dll")] private static extern nint DefWindowProc(nint hwnd, uint msg, nint wParam, nint lParam);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern uint RegisterWindowMessage(string name);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern nint LoadImage(nint inst, string name, uint type, int cx, int cy, uint flags);
    [DllImport("user32.dll")] private static extern bool DestroyIcon(nint icon);
    [DllImport("user32.dll")] private static extern nint CreatePopupMenu();
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool AppendMenu(nint menu, uint flags, nint id, string? text);
    [DllImport("user32.dll")] private static extern int TrackPopupMenu(nint menu, uint flags, int x, int y, int reserved, nint hwnd, nint rect);
    [DllImport("user32.dll")] private static extern bool DestroyMenu(nint menu);
    [DllImport("user32.dll")] private static extern bool GetCursorPos(out POINT pt);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(nint hwnd);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern bool Shell_NotifyIcon(uint msg, ref NOTIFYICONDATA data);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern nint GetModuleHandle(string? name);
}
