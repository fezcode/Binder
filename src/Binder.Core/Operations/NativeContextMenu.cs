using System.Runtime.InteropServices;
using System.Text;

namespace Binder.Core.Operations;

public enum ContextMenuResult { Dismissed, Invoked, RenameRequested }

/// <summary>
/// The real Windows context menu for some items (or a folder's background) — Binder's "More options".
/// Create, use and dispose on one STA thread (the UI thread). Shell-extension submenus ("Send to", archive
/// tools…) are filled in by forwarding menu messages to IContextMenu3 from a small hidden host window.
/// </summary>
public sealed class NativeContextMenu : IDisposable
{
    private const uint CMF_NORMAL = 0, CMF_EXPLORE = 0x4, CMF_CANRENAME = 0x10, CMF_EXTENDEDVERBS = 0x100;
    private const uint FirstId = 1, LastId = 0x7FFF;
    private const uint TPM_RETURNCMD = 0x100, TPM_RIGHTBUTTON = 0x2;
    private const uint GCS_VERBW = 4;

    private readonly IContextMenu menu;
    private readonly nint hmenu;
    private readonly List<nint> pidls;
    public int ItemCount { get; }

    private NativeContextMenu(IContextMenu menu, List<nint> pidls, bool extended)
    {
        this.menu = menu;
        this.pidls = pidls;
        hmenu = CreatePopupMenu();
        int hr = menu.QueryContextMenu(hmenu, 0, FirstId, LastId, CMF_NORMAL | CMF_EXPLORE | CMF_CANRENAME | (extended ? CMF_EXTENDEDVERBS : 0));
        ItemCount = hr >= 0 ? GetMenuItemCount(hmenu) : 0;
    }

    /// <summary>Menu for items that all live in one folder; null if they don't (or can't be resolved).</summary>
    public static NativeContextMenu? Create(IReadOnlyList<string> paths, bool extended = false)
    {
        if (paths.Count == 0) return null;
        string? parent = Path.GetDirectoryName(paths[0].TrimEnd('\\'));
        if (paths.Any(p => !string.Equals(Path.GetDirectoryName(p.TrimEnd('\\')), parent, StringComparison.OrdinalIgnoreCase))) return null;

        var absolute = new List<nint>();
        try
        {
            foreach (var p in paths)
            {
                if (SHParseDisplayName(p, 0, out nint pidl, 0, out _) != 0) return null;
                absolute.Add(pidl);
            }
            var iidFolder = IID_IShellFolder;
            if (SHBindToParent(absolute[0], ref iidFolder, out var folderObj, out _) != 0) return null;
            var folder = (IShellFolder)folderObj;
            var children = absolute.Select(ILFindLastID).ToArray();
            var iidMenu = IID_IContextMenu;
            folder.GetUIObjectOf(0, (uint)children.Length, children, ref iidMenu, 0, out var menuObj);
            Marshal.ReleaseComObject(folder);
            var result = new NativeContextMenu((IContextMenu)menuObj, absolute, extended);
            absolute = []; // owned by the menu now
            return result;
        }
        catch (COMException) { return null; }
        finally { foreach (var p in absolute) Marshal.FreeCoTaskMem(p); }
    }

    /// <summary>Menu for the empty space in a folder (New ▸, Paste, Properties, …).</summary>
    public static NativeContextMenu? CreateForBackground(string folderPath)
    {
        nint pidl = 0;
        try
        {
            if (SHParseDisplayName(folderPath, 0, out pidl, 0, out _) != 0) return null;
            var iidFolder = IID_IShellFolder;
            if (SHBindToObject(0, pidl, 0, ref iidFolder, out var folderObj) != 0) return null;
            var folder = (IShellFolder)folderObj;
            var iidMenu = IID_IContextMenu;
            folder.CreateViewObject(0, ref iidMenu, out var menuObj);
            Marshal.ReleaseComObject(folder);
            var result = new NativeContextMenu((IContextMenu)menuObj, [pidl], extended: false);
            pidl = 0;
            return result;
        }
        catch (COMException) { return null; }
        finally { if (pidl != 0) Marshal.FreeCoTaskMem(pidl); }
    }

    /// <summary>Shows the menu at a screen point (physical pixels) and runs the chosen command.</summary>
    /// <returns><see cref="ContextMenuResult.RenameRequested"/> when the user picked Rename: the app does inline rename instead.</returns>
    public ContextMenuResult Show(nint ownerWindow, int screenX, int screenY)
    {
        using var host = new MenuHost(ownerWindow, menu);
        SetForegroundWindow(host.Handle);
        uint id = TrackPopupMenuEx(hmenu, TPM_RETURNCMD | TPM_RIGHTBUTTON, screenX, screenY, host.Handle, 0);
        if (id < FirstId) return ContextMenuResult.Dismissed;

        var verb = new StringBuilder(256);
        if (menu.GetCommandString((nuint)(id - FirstId), GCS_VERBW, 0, verb, (uint)verb.Capacity) == 0
            && verb.ToString().Equals("rename", StringComparison.OrdinalIgnoreCase))
            return ContextMenuResult.RenameRequested;

        var info = new CMINVOKECOMMANDINFOEX
        {
            cbSize = Marshal.SizeOf<CMINVOKECOMMANDINFOEX>(),
            fMask = 0x4000 /* CMIC_MASK_UNICODE */ | 0x20000000 /* CMIC_MASK_PTINVOKE */,
            hwnd = ownerWindow,
            lpVerb = (nint)(id - FirstId),
            lpVerbW = (nint)(id - FirstId),
            nShow = 1, // SW_SHOWNORMAL
            ptInvoke = new POINT { X = screenX, Y = screenY },
        };
        try { menu.InvokeCommand(ref info); }
        catch (COMException) { } // the command reported its own failure (or was cancelled)
        return ContextMenuResult.Invoked;
    }

    public void Dispose()
    {
        DestroyMenu(hmenu);
        Marshal.ReleaseComObject(menu);
        foreach (var p in pidls) Marshal.FreeCoTaskMem(p);
    }

    /// <summary>A hidden popup owned by the app window; forwards owner-draw and submenu messages to the shell menu.</summary>
    private sealed class MenuHost : IDisposable
    {
        private static readonly WndProc Proc = HostProc;
        private static readonly ushort ClassAtom = Register();
        [ThreadStatic] private static IContextMenu? active;
        public nint Handle { get; }

        public MenuHost(nint owner, IContextMenu menu)
        {
            active = menu;
            Handle = CreateWindowExW(0x80 /* WS_EX_TOOLWINDOW */, (nint)ClassAtom, "", 0x80000000 /* WS_POPUP */, 0, 0, 0, 0, owner, 0, GetModuleHandleW(null), 0);
        }

        public void Dispose()
        {
            active = null;
            DestroyWindow(Handle);
        }

        private static ushort Register()
        {
            var wc = new WNDCLASSEXW
            {
                cbSize = Marshal.SizeOf<WNDCLASSEXW>(),
                lpfnWndProc = Marshal.GetFunctionPointerForDelegate(Proc),
                hInstance = GetModuleHandleW(null),
                lpszClassName = "BinderShellMenuHost",
            };
            return RegisterClassExW(ref wc);
        }

        private static nint HostProc(nint hwnd, uint msg, nuint wParam, nint lParam)
        {
            const uint WM_INITMENUPOPUP = 0x117, WM_DRAWITEM = 0x2B, WM_MEASUREITEM = 0x2C, WM_MENUCHAR = 0x120;
            if (active is not null && msg is WM_INITMENUPOPUP or WM_DRAWITEM or WM_MEASUREITEM or WM_MENUCHAR)
            {
                try
                {
                    if (active is IContextMenu3 m3 && m3.HandleMenuMsg2(msg, wParam, lParam, out nint result) == 0) return result;
                    if (active is IContextMenu2 m2 && m2.HandleMenuMsg(msg, wParam, lParam) == 0) return 0;
                }
                catch (COMException) { }
            }
            return DefWindowProcW(hwnd, msg, wParam, lParam);
        }
    }

    // ---- interop ---------------------------------------------------------------------------------------

    private static Guid IID_IShellFolder = new("000214e6-0000-0000-c000-000000000046");
    private static Guid IID_IContextMenu = new("000214e4-0000-0000-c000-000000000046");

    [ComImport, Guid("000214e6-0000-0000-c000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellFolder
    {
        void ParseDisplayName(nint hwnd, nint pbc, [MarshalAs(UnmanagedType.LPWStr)] string name, out uint eaten, out nint pidl, ref uint attributes);
        void EnumObjects(nint hwnd, uint flags, out nint enumIdList);
        void BindToObject(nint pidl, nint pbc, [In] ref Guid riid, [MarshalAs(UnmanagedType.Interface)] out object ppv);
        void BindToStorage(nint pidl, nint pbc, [In] ref Guid riid, out nint ppv);
        [PreserveSig] int CompareIDs(nint lParam, nint pidl1, nint pidl2);
        void CreateViewObject(nint hwndOwner, [In] ref Guid riid, [MarshalAs(UnmanagedType.Interface)] out object ppv);
        // Arrays in COM interfaces marshal as SAFEARRAY by default; the shell wants a plain pointer to the IDs.
        void GetAttributesOf(uint count, [In, MarshalAs(UnmanagedType.LPArray)] nint[] pidls, ref uint attributes);
        void GetUIObjectOf(nint hwndOwner, uint count, [In, MarshalAs(UnmanagedType.LPArray)] nint[] pidls, [In] ref Guid riid, nint reserved, [MarshalAs(UnmanagedType.Interface)] out object ppv);
        void GetDisplayNameOf(nint pidl, uint flags, nint name);
        void SetNameOf(nint hwnd, nint pidl, [MarshalAs(UnmanagedType.LPWStr)] string name, uint flags, out nint pidlOut);
    }

    [ComImport, Guid("000214e4-0000-0000-c000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IContextMenu
    {
        [PreserveSig] int QueryContextMenu(nint hmenu, uint indexMenu, uint idCmdFirst, uint idCmdLast, uint flags);
        void InvokeCommand(ref CMINVOKECOMMANDINFOEX info);
        [PreserveSig] int GetCommandString(nuint idCmd, uint type, nint reserved, [MarshalAs(UnmanagedType.LPWStr)] StringBuilder name, uint cchMax);
    }

    [ComImport, Guid("000214f4-0000-0000-c000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IContextMenu2 : IContextMenu
    {
        [PreserveSig] new int QueryContextMenu(nint hmenu, uint indexMenu, uint idCmdFirst, uint idCmdLast, uint flags);
        new void InvokeCommand(ref CMINVOKECOMMANDINFOEX info);
        [PreserveSig] new int GetCommandString(nuint idCmd, uint type, nint reserved, [MarshalAs(UnmanagedType.LPWStr)] StringBuilder name, uint cchMax);
        [PreserveSig] int HandleMenuMsg(uint msg, nuint wParam, nint lParam);
    }

    [ComImport, Guid("bcfce0a0-ec17-11d0-8d10-00a0c90f2719"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IContextMenu3 : IContextMenu2
    {
        [PreserveSig] new int QueryContextMenu(nint hmenu, uint indexMenu, uint idCmdFirst, uint idCmdLast, uint flags);
        new void InvokeCommand(ref CMINVOKECOMMANDINFOEX info);
        [PreserveSig] new int GetCommandString(nuint idCmd, uint type, nint reserved, [MarshalAs(UnmanagedType.LPWStr)] StringBuilder name, uint cchMax);
        [PreserveSig] new int HandleMenuMsg(uint msg, nuint wParam, nint lParam);
        [PreserveSig] int HandleMenuMsg2(uint msg, nuint wParam, nint lParam, out nint result);
    }

    [StructLayout(LayoutKind.Sequential)] private struct POINT { public int X, Y; }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct CMINVOKECOMMANDINFOEX
    {
        public int cbSize;
        public uint fMask;
        public nint hwnd;
        public nint lpVerb;
        public nint lpParameters;
        public nint lpDirectory;
        public int nShow;
        public uint dwHotKey;
        public nint hIcon;
        public nint lpTitle;
        public nint lpVerbW;
        public nint lpParametersW;
        public nint lpDirectoryW;
        public nint lpTitleW;
        public POINT ptInvoke;
    }

    private delegate nint WndProc(nint hwnd, uint msg, nuint wParam, nint lParam);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WNDCLASSEXW
    {
        public int cbSize;
        public uint style;
        public nint lpfnWndProc;
        public int cbClsExtra, cbWndExtra;
        public nint hInstance, hIcon, hCursor, hbrBackground;
        public string? lpszMenuName;
        public string lpszClassName;
        public nint hIconSm;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern int SHParseDisplayName(string name, nint bindCtx, out nint pidl, uint sfgaoIn, out uint sfgaoOut);
    [DllImport("shell32.dll")] private static extern int SHBindToParent(nint pidl, [In] ref Guid riid, [MarshalAs(UnmanagedType.Interface)] out object ppv, out nint pidlLast);
    [DllImport("shell32.dll")] private static extern int SHBindToObject(nint psf, nint pidl, nint pbc, [In] ref Guid riid, [MarshalAs(UnmanagedType.Interface)] out object ppv);
    [DllImport("shell32.dll")] private static extern nint ILFindLastID(nint pidl);
    [DllImport("user32.dll")] private static extern nint CreatePopupMenu();
    [DllImport("user32.dll")] private static extern bool DestroyMenu(nint hmenu);
    [DllImport("user32.dll")] private static extern int GetMenuItemCount(nint hmenu);
    [DllImport("user32.dll")] private static extern uint TrackPopupMenuEx(nint hmenu, uint flags, int x, int y, nint hwnd, nint tpm);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(nint hwnd);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern ushort RegisterClassExW(ref WNDCLASSEXW wc);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern nint CreateWindowExW(uint exStyle, nint cls, string name, uint style, int x, int y, int w, int h, nint parent, nint menu, nint instance, nint param);
    [DllImport("user32.dll")] private static extern bool DestroyWindow(nint hwnd);
    [DllImport("user32.dll")] private static extern nint DefWindowProcW(nint hwnd, uint msg, nuint wParam, nint lParam);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern nint GetModuleHandleW(string? name);
}
