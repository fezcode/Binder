using System.Runtime.InteropServices;
using Binder.Core.Shell;
using Xunit;

namespace Binder.Core.Tests.Shell;

/// <summary>
/// The data object a drag out offers, dropped into a folder through the shell's own drop handler (what the desktop and
/// Explorer windows use) and asked to move: the items must really move.
/// </summary>
[Collection("DiskHeavy")]
public class ShellDragTests
{
    [Fact]
    public void A_drop_asking_for_a_move_moves_the_items()
    {
        string root = Directory.CreateTempSubdirectory("binder-drag-").FullName;
        try
        {
            string from = Directory.CreateDirectory(Path.Combine(root, "from")).FullName;
            string other = Directory.CreateDirectory(Path.Combine(root, "other")).FullName;
            string to = Directory.CreateDirectory(Path.Combine(root, "to")).FullName;
            string a = Path.Combine(from, "a.txt"), b = Path.Combine(other, "b.txt"); // two folders, as in search results
            File.WriteAllText(a, "a");
            File.WriteAllText(b, "b");

            int effect = OnStaThread(() => DropInto(to, [a, b], ShellDrag.Move));

            _ = effect; // a shell drop may run the move in the background and report "none" here
            Assert.True(SpinUntil(() => File.Exists(Path.Combine(to, "a.txt")) && File.Exists(Path.Combine(to, "b.txt")) && !File.Exists(a) && !File.Exists(b)),
                "the items weren't moved");
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public void No_data_object_for_a_missing_item() =>
        Assert.Equal(0, ShellDrag.CreateDataObject([Path.Combine(Path.GetTempPath(), "binder-no-such-" + Guid.NewGuid())]));

    private static bool SpinUntil(Func<bool> done)
    {
        for (int i = 0; i < 100 && !done(); i++) Thread.Sleep(100);
        return done();
    }

    private static T OnStaThread<T>(Func<T> work)
    {
        T result = default!;
        Exception? failure = null;
        var t = new Thread(() => { try { result = work(); } catch (Exception e) { failure = e; } });
        t.SetApartmentState(ApartmentState.STA);
        t.Start();
        t.Join();
        if (failure is not null) throw failure;
        return result;
    }

    /// <summary>Enter, over and drop on the folder's drop target, as a drag of these items would.</summary>
    private static int DropInto(string folder, IReadOnlyList<string> items, uint effect)
    {
        OleInitialize(0);
        nint data = ShellDrag.CreateDataObject(items);
        Assert.NotEqual(0, data);
        try
        {
            SHGetDesktopFolder(out var desktop);
            desktop.ParseDisplayName(0, 0, folder, 0, out nint pidl, 0);
            Guid sf = typeof(IShellFolder).GUID, dt = typeof(IDropTarget).GUID;
            Assert.Equal(0, SHBindToObject(desktop, pidl, 0, ref sf, out var target));
            Marshal.FreeCoTaskMem(pidl);
            Assert.Equal(0, target.CreateViewObject(0, ref dt, out nint dropPtr));
            var drop = (IDropTarget)Marshal.GetObjectForIUnknown(dropPtr);
            var dataObject = Marshal.GetObjectForIUnknown(data);
            int e = (int)(ShellDrag.Copy | ShellDrag.Move);
            drop.DragEnter(dataObject, 1 | 4, 0, ref e);
            e = (int)effect;
            drop.DragOver(4, 0, ref e);
            e = (int)effect;
            drop.Drop(dataObject, 4, 0, ref e);
            return e;
        }
        finally { Marshal.Release(data); }
    }

    [ComImport, Guid("00000122-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDropTarget
    {
        [PreserveSig] int DragEnter([MarshalAs(UnmanagedType.IUnknown)] object data, int keys, long pt, ref int effect);
        [PreserveSig] int DragOver(int keys, long pt, ref int effect);
        [PreserveSig] int DragLeave();
        [PreserveSig] int Drop([MarshalAs(UnmanagedType.IUnknown)] object data, int keys, long pt, ref int effect);
    }

    [ComImport, Guid("000214E6-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellFolder
    {
        void ParseDisplayName(nint hwnd, nint bc, [MarshalAs(UnmanagedType.LPWStr)] string name, nint eaten, out nint pidl, nint attributes);
        void EnumObjects(); void BindToObject(); void BindToStorage(); void CompareIDs();
        [PreserveSig] int CreateViewObject(nint hwnd, ref Guid riid, out nint ppv);
    }

    [DllImport("shell32.dll")] private static extern int SHGetDesktopFolder(out IShellFolder folder);
    [DllImport("shell32.dll")] private static extern int SHBindToObject(IShellFolder parent, nint pidl, nint bc, ref Guid riid, out IShellFolder folder);
    [DllImport("ole32.dll")] private static extern int OleInitialize(nint reserved);
}
