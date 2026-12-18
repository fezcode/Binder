using System.Runtime.InteropServices;
using System.Text;

namespace Binder.Core.Operations;

/// <summary>
/// Files on the Windows clipboard the way Explorer does it: CF_HDROP plus "Preferred DropEffect"
/// (2 = move for cut, 5 = copy), so copy/cut in Binder pastes in Explorer and vice versa.
/// </summary>
public static class FileClipboard
{
    private const uint CF_UNICODETEXT = 13, CF_HDROP = 15, GMEM_MOVEABLE = 0x2;
    private const int DROPEFFECT_COPY = 1, DROPEFFECT_MOVE = 2, DROPEFFECT_LINK = 4;
    private static readonly uint PreferredDropEffect = RegisterClipboardFormatW("Preferred DropEffect");

    // Server items (sftp://…) can't go on the Windows clipboard: no other program could use them. Binder keeps them
    // itself, valid until anything else is put on the clipboard (its sequence number moves on).
    private static (IReadOnlyList<string> Paths, bool Cut)? remote;
    private static uint remoteSequence;

    private static (IReadOnlyList<string> Paths, bool Cut)? CurrentRemote =>
        remote is { } r && GetClipboardSequenceNumber() == remoteSequence ? r : null;

    public static bool SetFiles(IReadOnlyList<string> paths, bool cut)
    {
        if (paths.Any(Places.Location.IsRemote))
        {
            // The Windows clipboard is emptied, so an older copy can't be pasted elsewhere by mistake.
            if (!WithClipboard(empty: true, () => true)) return false;
            remote = (paths.ToList(), cut);
            remoteSequence = GetClipboardSequenceNumber();
            return true;
        }
        remote = null;
        // DROPFILES header (20 bytes) + double-null-terminated UTF-16 path list.
        var list = Encoding.Unicode.GetBytes(string.Join('\0', paths) + "\0\0");
        var drop = new byte[20 + list.Length];
        BitConverter.GetBytes(20).CopyTo(drop, 0);  // pFiles: offset of the list
        BitConverter.GetBytes(1).CopyTo(drop, 16);  // fWide: Unicode
        list.CopyTo(drop, 20);
        int effect = cut ? DROPEFFECT_MOVE : DROPEFFECT_COPY | DROPEFFECT_LINK;
        return WithClipboard(empty: true, () =>
            Put(CF_HDROP, drop) && Put(PreferredDropEffect, BitConverter.GetBytes(effect)));
    }

    public static bool HasFiles() => CurrentRemote is not null || IsClipboardFormatAvailable(CF_HDROP);

    /// <summary>Files on the Windows clipboard itself (what other programs see).</summary>
    public static bool HasWindowsFiles() => IsClipboardFormatAvailable(CF_HDROP);

    public static (IReadOnlyList<string> Paths, bool Cut)? GetFiles()
    {
        if (CurrentRemote is { } r) return r;
        remote = null;
        (IReadOnlyList<string>, bool)? result = null;
        WithClipboard(empty: false, () =>
        {
            nint drop = GetClipboardData(CF_HDROP);
            if (drop == 0) return true;
            uint count = DragQueryFileW(drop, 0xFFFFFFFF, null, 0);
            var paths = new List<string>((int)count);
            for (uint i = 0; i < count; i++)
            {
                uint len = DragQueryFileW(drop, i, null, 0);
                var sb = new StringBuilder((int)len + 1);
                DragQueryFileW(drop, i, sb, len + 1);
                paths.Add(sb.ToString());
            }
            bool cut = false;
            nint effect = GetClipboardData(PreferredDropEffect);
            if (effect != 0 && GlobalLock(effect) is var p && p != 0)
            {
                try { cut = (Marshal.ReadInt32(p) & DROPEFFECT_MOVE) != 0 && (Marshal.ReadInt32(p) & DROPEFFECT_COPY) == 0; }
                finally { GlobalUnlock(effect); }
            }
            result = (paths, cut);
            return true;
        });
        return result;
    }

    /// <summary>Empties the clipboard (after a cut-paste, as Explorer does).</summary>
    public static void Clear()
    {
        remote = null;
        WithClipboard(empty: true, () => true);
    }

    internal static string? GetTextForTests()
    {
        string? text = null;
        WithClipboard(empty: false, () =>
        {
            nint h = GetClipboardData(CF_UNICODETEXT);
            if (h != 0 && GlobalLock(h) is var p && p != 0)
            {
                try { text = Marshal.PtrToStringUni(p); }
                finally { GlobalUnlock(h); }
            }
            return true;
        });
        return text;
    }

    internal static void SetTextForTests(string? text) =>
        WithClipboard(empty: true, () => text is null || Put(CF_UNICODETEXT, Encoding.Unicode.GetBytes(text + "\0")));

    private static bool Put(uint format, byte[] data)
    {
        nint h = GlobalAlloc(GMEM_MOVEABLE, (nuint)data.Length);
        if (h == 0) return false;
        nint p = GlobalLock(h);
        Marshal.Copy(data, 0, p, data.Length);
        GlobalUnlock(h);
        if (SetClipboardData(format, h) != 0) return true; // the clipboard owns the memory now
        GlobalFree(h);
        return false;
    }

    // SetClipboardData needs an owner window; a throwaway message-only window serves. The data stays on the
    // clipboard after the window is destroyed because it is rendered immediately.
    private static bool WithClipboard(bool empty, Func<bool> work)
    {
        nint window = CreateWindowExW(0, "STATIC", "", 0, 0, 0, 0, 0, new nint(-3) /* HWND_MESSAGE */, 0, 0, 0);
        try
        {
            for (int attempt = 0; ; attempt++)
            {
                if (OpenClipboard(window)) break;
                if (attempt == 10) return false; // another app is holding the clipboard
                Thread.Sleep(20);
            }
            try
            {
                if (empty) EmptyClipboard();
                return work();
            }
            finally { CloseClipboard(); }
        }
        finally { if (window != 0) DestroyWindow(window); }
    }

    [DllImport("user32.dll", SetLastError = true)] private static extern bool OpenClipboard(nint owner);
    [DllImport("user32.dll")] private static extern bool CloseClipboard();
    [DllImport("user32.dll")] private static extern bool EmptyClipboard();
    [DllImport("user32.dll")] private static extern nint SetClipboardData(uint format, nint mem);
    [DllImport("user32.dll")] private static extern nint GetClipboardData(uint format);
    [DllImport("user32.dll")] private static extern bool IsClipboardFormatAvailable(uint format);
    [DllImport("user32.dll")] private static extern uint GetClipboardSequenceNumber();
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern uint RegisterClipboardFormatW(string name);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern nint CreateWindowExW(uint exStyle, string cls, string name, uint style, int x, int y, int w, int h, nint parent, nint menu, nint instance, nint param);
    [DllImport("user32.dll")] private static extern bool DestroyWindow(nint window);
    [DllImport("kernel32.dll")] private static extern nint GlobalAlloc(uint flags, nuint bytes);
    [DllImport("kernel32.dll")] private static extern nint GlobalLock(nint mem);
    [DllImport("kernel32.dll")] private static extern bool GlobalUnlock(nint mem);
    [DllImport("kernel32.dll")] private static extern nint GlobalFree(nint mem);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern uint DragQueryFileW(nint drop, uint index, StringBuilder? file, uint size);
}
