using System.Runtime.InteropServices;

namespace Binder.Core.Shell;

/// <summary>Media details for the List view's extra columns and Get Info. Each is null when the file doesn't have it.</summary>
/// <param name="Dimensions">"1920 × 1080" for images and videos.</param>
/// <param name="Duration">Length of audio and video.</param>
/// <param name="Authors">Authors or artists, joined with ", ".</param>
/// <param name="Comment">The file's comment.</param>
public sealed record MediaInfo(string? Dimensions, TimeSpan? Duration, string? Authors, string? Comment);

/// <summary>Reads (and for comments, writes) Windows property-system values: the ones Explorer's Details pane shows.</summary>
public static class ShellProperties
{
    private static readonly Guid ImageProps = new("6444048F-4C8B-11D1-8B70-080036B11A03");
    private static readonly Guid VideoProps = new("64440491-4C8B-11D1-8B70-080036B11A03");
    private static readonly Guid MediaProps = new("64440490-4C8B-11D1-8B70-080036B11A03");
    private static readonly Guid SummaryProps = new("F29F85E0-4FF9-1068-AB91-08002B27B3D9");

    private static readonly PROPERTYKEY ImageDimensions = new(ImageProps, 13);  // System.Image.Dimensions
    private static readonly PROPERTYKEY ImageWidth = new(ImageProps, 3);        // System.Image.HorizontalSize
    private static readonly PROPERTYKEY ImageHeight = new(ImageProps, 4);       // System.Image.VerticalSize
    private static readonly PROPERTYKEY FrameWidth = new(VideoProps, 3);        // System.Video.FrameWidth
    private static readonly PROPERTYKEY FrameHeight = new(VideoProps, 4);       // System.Video.FrameHeight
    private static readonly PROPERTYKEY Duration = new(MediaProps, 3);          // System.Media.Duration
    private static readonly PROPERTYKEY Author = new(SummaryProps, 4);          // System.Author
    private static readonly PROPERTYKEY Comment = new(SummaryProps, 6);         // System.Comment

    private static readonly MediaInfo Nothing = new(null, null, null, null);

    /// <summary>The file's media details; all null when it can't be read (missing, locked, no property handler).</summary>
    public static MediaInfo Read(string path)
    {
        var store = Open(path, GPS_DEFAULT);
        if (store is null) return Nothing;
        try
        {
            string? dimensions =
                Size(store, ImageWidth, ImageHeight)
                ?? Text(store, ImageDimensions)?.Replace("‪", "").Replace("‬", "").Replace(" x ", " × ")
                ?? Size(store, FrameWidth, FrameHeight);
            TimeSpan? duration = Number(store, Duration) is { } ticks and > 0 ? TimeSpan.FromTicks((long)ticks) : null;
            return new MediaInfo(dimensions, duration, Text(store, Author), Text(store, Comment));
        }
        catch (Exception e) when (e is COMException or InvalidCastException or ArgumentException)
        {
            return Nothing;
        }
        finally
        {
            Marshal.ReleaseComObject(store);
        }
    }

    /// <summary>Sets the file's comment (null or empty removes it) and saves it into the file.</summary>
    /// <returns>False if the file can't take a comment or couldn't be written.</returns>
    public static bool WriteComment(string path, string? comment)
    {
        // A file another program is busy with for a moment (antivirus, the indexer, a thumbnailer) can't be opened
        // for writing; try again shortly before giving up.
        for (int attempt = 0; attempt < 3; attempt++)
        {
            if (TryWriteComment(path, comment)) return true;
            if (!File.Exists(path)) return false;
            Thread.Sleep(150);
        }
        return false;
    }

    private static bool TryWriteComment(string path, string? comment)
    {
        var store = Open(path, GPS_READWRITE);
        if (store is null) return false;
        var value = new PROPVARIANT();
        try
        {
            if (!string.IsNullOrEmpty(comment))
            {
                value.vt = VT_LPWSTR;
                value.p = Marshal.StringToCoTaskMemUni(comment); // freed by PropVariantClear
            }
            var key = Comment;
            return store.SetValue(ref key, ref value) >= 0 && store.Commit() >= 0;
        }
        catch (COMException)
        {
            return false;
        }
        finally
        {
            PropVariantClear(ref value);
            // Release at once: a read-write store keeps the file open.
            Marshal.ReleaseComObject(store);
        }
    }

    private static IPropertyStore? Open(string path, int flags)
    {
        try
        {
            var iid = typeof(IPropertyStore).GUID;
            return SHGetPropertyStoreFromParsingName(Path.GetFullPath(path), 0, flags, ref iid, out var store) >= 0 ? store : null;
        }
        catch (Exception e) when (e is COMException or ArgumentException or IOException)
        {
            return null;
        }
    }

    private static string? Size(IPropertyStore store, PROPERTYKEY width, PROPERTYKEY height) =>
        Number(store, width) is { } w and > 0 && Number(store, height) is { } h and > 0 ? $"{w} × {h}" : null;

    /// <summary>A whole-number value, or null if it's missing or not a number.</summary>
    private static ulong? Number(IPropertyStore store, PROPERTYKEY key)
    {
        if (!TryGet(store, key, out var v)) return null;
        try
        {
            return v.vt switch
            {
                VT_UI2 => (ushort)v.p,
                VT_UI4 or VT_UINT => (uint)v.p,
                VT_I4 or VT_INT => (int)v.p >= 0 ? (ulong)(int)v.p : null,
                VT_UI8 => (ulong)v.p,
                VT_I8 => (long)v.p >= 0 ? (ulong)(long)v.p : null,
                _ => null,
            };
        }
        finally { PropVariantClear(ref v); }
    }

    /// <summary>A text value (lists joined with ", "), or null if it's missing, empty or not text.</summary>
    private static string? Text(IPropertyStore store, PROPERTYKEY key)
    {
        if (!TryGet(store, key, out var v)) return null;
        try
        {
            string? s = v.vt switch
            {
                VT_LPWSTR => Marshal.PtrToStringUni(v.p),
                VT_BSTR => Marshal.PtrToStringBSTR(v.p),
                VT_VECTOR | VT_LPWSTR => string.Join(", ", Enumerable.Range(0, (int)v.cElems)
                    .Select(i => Marshal.PtrToStringUni(Marshal.ReadIntPtr(v.pElems, i * IntPtr.Size)))
                    .Where(x => !string.IsNullOrWhiteSpace(x))),
                _ => null,
            };
            return string.IsNullOrWhiteSpace(s) ? null : s.Trim();
        }
        finally { PropVariantClear(ref v); }
    }

    private static bool TryGet(IPropertyStore store, PROPERTYKEY key, out PROPVARIANT value)
    {
        value = default;
        if (store.GetValue(ref key, out value) < 0) return false;
        if (value.vt is VT_EMPTY or VT_NULL) { PropVariantClear(ref value); return false; }
        return true;
    }

    private const int GPS_DEFAULT = 0;
    private const int GPS_READWRITE = 2;

    private const ushort VT_EMPTY = 0, VT_NULL = 1, VT_I4 = 3, VT_BSTR = 8, VT_UI2 = 18, VT_UI4 = 19,
        VT_I8 = 20, VT_UI8 = 21, VT_INT = 22, VT_UINT = 23, VT_LPWSTR = 31, VT_VECTOR = 0x1000;

    [StructLayout(LayoutKind.Sequential)]
    private readonly struct PROPERTYKEY(Guid fmtid, uint pid)
    {
        public readonly Guid fmtid = fmtid;
        public readonly uint pid = pid;
    }

    /// <summary>Only the parts of PROPVARIANT read here: the type, a scalar or pointer, and a counted array.</summary>
    [StructLayout(LayoutKind.Explicit, Size = 24)]
    private struct PROPVARIANT
    {
        [FieldOffset(0)] public ushort vt;
        [FieldOffset(8)] public nint p;        // scalar values and string pointers
        [FieldOffset(8)] public uint cElems;   // vectors: count…
        [FieldOffset(16)] public nint pElems;  // …and elements
    }

    [ComImport, Guid("886d8eeb-8cf2-4446-8d02-cdba1dbdcf99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPropertyStore
    {
        [PreserveSig] int GetCount(out uint count);
        [PreserveSig] int GetAt(uint index, out PROPERTYKEY key);
        [PreserveSig] int GetValue(ref PROPERTYKEY key, out PROPVARIANT value);
        [PreserveSig] int SetValue(ref PROPERTYKEY key, ref PROPVARIANT value);
        [PreserveSig] int Commit();
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHGetPropertyStoreFromParsingName(
        string path, nint bindContext, int flags, ref Guid riid,
        [MarshalAs(UnmanagedType.Interface)] out IPropertyStore store);

    [DllImport("ole32.dll")]
    private static extern int PropVariantClear(ref PROPVARIANT value);
}
