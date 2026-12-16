using System.Runtime.InteropServices;

namespace Binder.Core.Shell;

/// <summary>
/// Dragging files out the way Explorer does: a shell data object for the items (<c>BHID_DataObject</c>) and
/// <c>SHDoDragDrop</c>. Explorer, the desktop and other apps then copy or move them themselves. WinUI's own drag
/// offers StorageItems, which the desktop accepts and then does nothing with for a move.
/// </summary>
public static class ShellDrag
{
    public const uint Copy = 1, Move = 2, Link = 4;

    /// <summary>Runs the drag (modal until the button is let go): the effect the drop target reported, or null when
    /// the items couldn't be offered (Binder's own drag is used instead).</summary>
    public static uint? Run(nint owner, IReadOnlyList<string> paths)
    {
        nint data = CreateDataObject(paths);
        if (data == 0) return null;
        try
        {
            OleInitialize(0); // already done on a UI thread (S_FALSE); DoDragDrop needs it
            int hr = SHDoDragDrop(owner, data, 0, Copy | Move | Link, out uint effect);
            return hr >= 0 ? effect : null;
        }
        finally { Marshal.Release(data); }
    }

    /// <summary>The shell's data object for these items (an <c>IDataObject</c> pointer the caller releases), 0 if one
    /// of them can't be found. Items may come from different folders (search results).</summary>
    internal static nint CreateDataObject(IReadOnlyList<string> paths)
    {
        if (paths.Count == 0) return 0;
        var pidls = new nint[paths.Count];
        int made = 0;
        try
        {
            foreach (var path in paths)
            {
                if (SHParseDisplayName(path, 0, out nint pidl, 0, out _) != 0) return 0;
                pidls[made++] = pidl;
            }
            if (SHCreateShellItemArrayFromIDLists((uint)made, pidls, out var array) != 0) return 0;
            try
            {
                Guid bhid = BHID_DataObject, iid = IID_IDataObject;
                return array.BindToHandler(0, ref bhid, ref iid, out nint data) == 0 ? data : 0;
            }
            finally { Marshal.ReleaseComObject(array); }
        }
        finally
        {
            for (int i = 0; i < made; i++) Marshal.FreeCoTaskMem(pidls[i]);
        }
    }

    private static readonly Guid BHID_DataObject = new("b8c0bd9f-ed24-455c-83e6-d5390c4fe8c4");
    private static readonly Guid IID_IDataObject = new("0000010e-0000-0000-c000-000000000046");

    [ComImport, Guid("b63ea76d-1f85-456f-a19c-48159efa858b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItemArray
    {
        [PreserveSig] int BindToHandler(nint bindContext, ref Guid bhid, ref Guid riid, out nint ppv);
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern int SHParseDisplayName(string name, nint bindCtx, out nint pidl, uint sfgaoIn, out uint sfgaoOut);
    [DllImport("shell32.dll")] private static extern int SHCreateShellItemArrayFromIDLists(uint count, [In] nint[] pidls, out IShellItemArray array);
    [DllImport("shell32.dll")] private static extern int SHDoDragDrop(nint hwnd, nint data, nint dropSource, uint okEffects, out uint effect);
    [DllImport("ole32.dll")] private static extern int OleInitialize(nint reserved);
}
