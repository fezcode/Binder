using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using static Binder.Core.Shell.NativeMethods;

namespace Binder.Core.Shell;

/// <summary>
/// One background STA thread for shell icon calls. Shell image APIs expect a single-threaded COM apartment;
/// called from thread-pool (MTA) threads they intermittently return blank icons inside the app.
/// </summary>
internal static class ShellThread
{
    private static readonly System.Collections.Concurrent.BlockingCollection<Action> work = [];

    static ShellThread()
    {
        var thread = new Thread(() => { foreach (var job in work.GetConsumingEnumerable()) job(); })
        {
            IsBackground = true,
            Name = "Binder shell icons",
        };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
    }

    public static T Run<T>(Func<T> func)
    {
        if (Thread.CurrentThread.GetApartmentState() == ApartmentState.STA && Thread.CurrentThread.Name == "Binder shell icons")
            return func();
        var done = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        work.Add(() =>
        {
            try { done.SetResult(func()); }
            catch (Exception e) { done.SetException(e); }
        });
        return done.Task.GetAwaiter().GetResult();
    }
}

/// <summary>A premultiplied BGRA bitmap, top-down rows.</summary>
public sealed record IconImage(int Width, int Height, byte[] Bgra);

/// <summary>
/// File and folder icons from the Windows shell. Call from a background thread, never the UI thread.
/// Icons that look the same for every file of a type share one cache entry.
/// </summary>
public sealed class IconProvider
{
    private static readonly HashSet<string> PerFileExtensions = new(StringComparer.OrdinalIgnoreCase) { ".exe", ".lnk", ".ico", ".url" };
    private static Guid FactoryId = new("bcc18b79-ba16-442f-80c4-8a59c30c463b");
    // Lazy: concurrent first requests for one icon share a single shell call instead of racing.
    private readonly ConcurrentDictionary<string, Lazy<IconImage>> cache = new(StringComparer.OrdinalIgnoreCase);

    public IconImage Get(string path, bool isFolder, int sizePx)
    {
        string key = CacheKey(path, isFolder) + "|" + sizePx;
        var lazy = cache.GetOrAdd(key, _ => new Lazy<IconImage>(() => ShellThread.Run(() => Load(path, isFolder, sizePx))));
        var icon = lazy.Value;
        // Never keep a blank icon: the shell sometimes hands one back transiently. Try again next time.
        if (IsBlank(icon)) cache.TryRemove(new KeyValuePair<string, Lazy<IconImage>>(key, lazy));
        return icon;
    }

    private static bool IsBlank(IconImage icon)
    {
        for (int i = 3; i < icon.Bgra.Length; i += 4) if (icon.Bgra[i] != 0) return false;
        return true;
    }

    private static string CacheKey(string path, bool isFolder)
    {
        if (isFolder) return File.Exists(Path.Combine(path, "desktop.ini")) || IsDriveRoot(path) ? path : "<folder>";
        string ext = Path.GetExtension(path);
        if (PerFileExtensions.Contains(ext)) return path;
        return string.IsNullOrEmpty(ext) ? "<file>" : ext;
    }

    private static bool IsDriveRoot(string path) => Path.GetPathRoot(path) is { } r && string.Equals(r.TrimEnd('\\'), path.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);

    private static IconImage Load(string path, bool isFolder, int size)
    {
        try
        {
            SHCreateItemFromParsingName(path, 0, ref FactoryId, out var factory);
            try
            {
                factory.GetImage(new SIZE { cx = size, cy = size }, SIIGBF.IconOnly, out nint hbm);
                IconImage image;
                try { image = FromBitmap(hbm, size); }
                finally { DeleteObject(hbm); }
                return IsBlank(image) ? FromTypeIcon(path, isFolder, size) : image;
            }
            finally { Marshal.ReleaseComObject(factory); }
        }
        catch (Exception e) when (e is COMException or ArgumentException or FileNotFoundException or UnauthorizedAccessException)
        {
            return FromTypeIcon(path, isFolder, size);
        }
    }

    // Fallback for items the shell cannot parse (very long paths, vanished files): the generic icon for the type.
    private static IconImage FromTypeIcon(string path, bool isFolder, int size)
    {
        var info = new SHFILEINFOW();
        uint flags = SHGFI_ICON | SHGFI_USEFILEATTRIBUTES | (size <= 16 ? SHGFI_SMALLICON : SHGFI_LARGEICON);
        SHGetFileInfoW(isFolder ? "folder" : "x" + Path.GetExtension(path),
            isFolder ? FILE_ATTRIBUTE_DIRECTORY : FILE_ATTRIBUTE_NORMAL, ref info, (uint)Marshal.SizeOf<SHFILEINFOW>(), flags);
        if (info.hIcon == 0) return new IconImage(size, size, new byte[size * size * 4]);
        try
        {
            if (!GetIconInfo(info.hIcon, out var ii)) return new IconImage(size, size, new byte[size * size * 4]);
            try { return Fit(FromBitmap(ii.hbmColor, 0), size); }
            finally { DeleteObject(ii.hbmColor); DeleteObject(ii.hbmMask); }
        }
        finally { DestroyIcon(info.hIcon); }
    }

    private static IconImage FromBitmap(nint hbm, int expected)
    {
        GetObjectW(hbm, Marshal.SizeOf<BITMAP>(), out var bmp);
        int w = bmp.bmWidth, h = Math.Abs(bmp.bmHeight);
        var header = new BITMAPINFOHEADER
        {
            biSize = Marshal.SizeOf<BITMAPINFOHEADER>(), biWidth = w, biHeight = -h, // negative = top-down
            biPlanes = 1, biBitCount = 32,
        };
        var bits = new byte[w * h * 4];
        nint dc = CreateCompatibleDC(0);
        try { GetDIBits(dc, hbm, 0, (uint)h, bits, ref header, 0); }
        finally { DeleteDC(dc); }
        Premultiply(bits);
        var img = new IconImage(w, h, bits);
        return expected > 0 ? Fit(img, expected) : img;
    }

    /// <summary>
    /// Shell bitmaps carry straight alpha; XAML wants premultiplied. A bitmap with no alpha at all is opaque.
    /// </summary>
    private static void Premultiply(byte[] bgra)
    {
        bool hasAlpha = false;
        for (int i = 3; i < bgra.Length; i += 4) if (bgra[i] != 0) { hasAlpha = true; break; }
        for (int i = 0; i < bgra.Length; i += 4)
        {
            if (!hasAlpha) { bgra[i + 3] = 255; continue; }
            int a = bgra[i + 3];
            if (a == 255) continue;
            bgra[i] = (byte)(bgra[i] * a / 255);
            bgra[i + 1] = (byte)(bgra[i + 1] * a / 255);
            bgra[i + 2] = (byte)(bgra[i + 2] * a / 255);
        }
    }

    // Centers (or crops) the bitmap on a size×size canvas so callers always get the size they asked for.
    private static IconImage Fit(IconImage img, int size)
    {
        if (img.Width == size && img.Height == size) return img;
        var dst = new byte[size * size * 4];
        int ox = (size - img.Width) / 2, oy = (size - img.Height) / 2;
        for (int y = 0; y < img.Height; y++)
        {
            int dy = y + oy;
            if (dy < 0 || dy >= size) continue;
            for (int x = 0; x < img.Width; x++)
            {
                int dx = x + ox;
                if (dx < 0 || dx >= size) continue;
                Buffer.BlockCopy(img.Bgra, (y * img.Width + x) * 4, dst, (dy * size + dx) * 4, 4);
            }
        }
        return new IconImage(size, size, dst);
    }
}
