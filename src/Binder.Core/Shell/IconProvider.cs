using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using static Binder.Core.Shell.NativeMethods;

namespace Binder.Core.Shell;

/// <summary>A premultiplied BGRA bitmap, top-down rows.</summary>
public sealed record IconImage(int Width, int Height, byte[] Bgra);

/// <summary>
/// File and folder icons from the Windows shell, loaded on <see cref="ShellWorkers"/> (STA threads, newest
/// request first). Icons that look the same for every file of a type share one cache entry.
/// </summary>
public sealed class IconProvider
{
    private static readonly HashSet<string> PerFileExtensions = new(StringComparer.OrdinalIgnoreCase) { ".exe", ".lnk", ".ico", ".url" };
    private static Guid FactoryId = new("bcc18b79-ba16-442f-80c4-8a59c30c463b");
    private static readonly ShellWorkers Workers = new(Math.Clamp(Environment.ProcessorCount / 2, 2, 4));
    // Thumbnails have threads of their own: a folder's or a big video's thumbnail can take a long time, and icons
    // (cached per type, so quick) must never wait behind them.
    private static readonly ShellWorkers ThumbnailWorkers = new(Math.Clamp(Environment.ProcessorCount / 2, 2, 4));
    // One task per icon: concurrent first requests for the same icon share a single shell call.
    private readonly ConcurrentDictionary<string, Task<IconImage>> cache = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Safe to call from the UI thread: all disk and shell work happens on the shell workers.</summary>
    public async Task<IconImage> GetAsync(string path, bool isFolder, int sizePx)
    {
        path = ShellPath(path, isFolder);
        // A folder's key needs a disk check (desktop.ini), so it is worked out on a worker too.
        string key = (isFolder ? await Workers.RunAsync(() => CacheKey(path, true)) : CacheKey(path, false)) + "|" + sizePx;
        var task = cache.GetOrAdd(key, _ => Workers.RunAsync(() => LoadWithRetry(path, isFolder, sizePx)));
        IconImage icon;
        try { icon = await task; }
        catch
        {
            cache.TryRemove(new KeyValuePair<string, Task<IconImage>>(key, task));
            throw;
        }
        // Never keep a blank icon: the shell sometimes hands one back transiently. Try again next time.
        if (IsBlank(icon)) cache.TryRemove(new KeyValuePair<string, Task<IconImage>>(key, task));
        return icon;
    }

    /// <summary>A thumbnail (not cached: thumbnails are per file). Falls back to the icon unless <paramref name="iconFallback"/>
    /// is off; null if nothing is available, or when <paramref name="wanted"/> says by the time a worker gets to it that
    /// it's no longer needed (the folder was left, the tile was recycled).</summary>
    internal static Task<IconImage?> LoadThumbnailAsync(string path, int size, Func<bool>? wanted = null, bool iconFallback = true) => ThumbnailWorkers.RunAsync(() =>
    {
        if (wanted?.Invoke() == false) return null;
        if (Places.Location.IsRemote(path))
        {
            if (!iconFallback) return null; // a server file's content is never fetched for a picture
            var typeIcon = LoadWithRetry(ShellPath(path, false), false, Math.Min(size, 256));
            return IsBlank(typeIcon) ? null : typeIcon;
        }
        try
        {
            SHCreateItemFromParsingName(path, 0, ref FactoryId, out var factory);
            try
            {
                factory.GetImage(new SIZE { cx = size, cy = size }, SIIGBF.ThumbnailOnly | SIIGBF.BiggerSizeOk, out nint hbm);
                try
                {
                    var image = FromBitmap(hbm, 0);
                    if (!IsBlank(image)) return image;
                }
                finally { DeleteObject(hbm); }
            }
            catch (COMException) { } // no thumbnail handler for this type
            finally { Marshal.ReleaseComObject(factory); }
        }
        catch (Exception e) when (e is COMException or ArgumentException or FileNotFoundException or UnauthorizedAccessException) { return null; }
        if (!iconFallback) return null;
        var icon = LoadWithRetry(path, Directory.Exists(path), Math.Min(size, 256));
        return IsBlank(icon) ? null : icon;
    });

    /// <summary>The item's icon only (never reads file content).</summary>
    internal static Task<IconImage?> LoadIconOnlyAsync(string path, int size) => Workers.RunAsync(() =>
    {
        path = ShellPath(path, false);
        var icon = LoadWithRetry(path, Directory.Exists(path), Math.Min(size, 256));
        return IsBlank(icon) ? null : icon;
    });

    private const uint SHGFI_ADDOVERLAYS = 0x20, SHGFI_OVERLAYINDEX = 0x40;

    /// <summary>
    /// The small icon with the badge an app put on this item (OneDrive sync state, Git status…), exactly as
    /// Explorer draws it; null when the item has no badge (then the shared icon is right). Never cached: badges
    /// change as items sync or change.
    /// </summary>
    /// <param name="wanted">Checked when a worker reaches the job: rows scrolled away since are skipped, so a fast
    /// scroll doesn't queue thousands of shell calls ahead of the icons now on screen.</param>
    public static Task<IconImage?> GetWithOverlayAsync(string path, bool isFolder, Func<bool>? wanted = null) => Workers.RunAsync(() =>
    {
        if (wanted?.Invoke() == false || !Path.Exists(path)) return null;
        var info = new SHFILEINFOW();
        // The overlay index comes back in the top byte of iIcon (SHGFI_OVERLAYINDEX needs SHGFI_ICON too).
        if (SHGetFileInfoW(path, 0, ref info, (uint)Marshal.SizeOf<SHFILEINFOW>(), SHGFI_ICON | SHGFI_SMALLICON | SHGFI_OVERLAYINDEX) == 0) return null;
        if (info.hIcon != 0) DestroyIcon(info.hIcon);
        if (((info.iIcon >> 24) & 0xFF) == 0) return null;

        var badged = SmallIcon(path, SHGFI_ADDOVERLAYS);
        if (badged is null || IsBlank(badged)) return null;
        // The overlay index is occasionally set under heavy shell load with nothing drawn: only a picture that
        // really differs from the plain icon counts as a badge.
        var plain = SmallIcon(path, 0);
        return plain is not null && plain.Bgra.AsSpan().SequenceEqual(badged.Bgra) ? null : badged;
    });

    private static IconImage? SmallIcon(string path, uint extraFlags)
    {
        var info = new SHFILEINFOW();
        if (SHGetFileInfoW(path, 0, ref info, (uint)Marshal.SizeOf<SHFILEINFOW>(), SHGFI_ICON | SHGFI_SMALLICON | extraFlags) == 0 || info.hIcon == 0) return null;
        try
        {
            if (!GetIconInfo(info.hIcon, out var ii)) return null;
            try { return Fit(FromBitmap(ii.hbmColor, 0), 16); }
            finally { DeleteObject(ii.hbmColor); DeleteObject(ii.hbmMask); }
        }
        finally { DestroyIcon(info.hIcon); }
    }

    /// <summary>Blocking form for background callers and tests. Never call from a shell worker.</summary>
    public IconImage Get(string path, bool isFolder, int sizePx) => GetAsync(path, isFolder, sizePx).GetAwaiter().GetResult();

    /// <summary>The shell occasionally returns an empty bitmap under concurrent load; it succeeds when asked again.</summary>
    private static IconImage LoadWithRetry(string path, bool isFolder, int size)
    {
        var icon = Load(path, isFolder, size);
        for (int attempt = 0; attempt < 2 && IsBlank(icon); attempt++)
        {
            Thread.Sleep(15);
            icon = Load(path, isFolder, size);
        }
        return icon;
    }

    private static bool IsBlank(IconImage icon)
    {
        for (int i = 3; i < icon.Bgra.Length; i += 4) if (icon.Bgra[i] != 0) return false;
        return true;
    }

    /// <summary>
    /// The path to give the shell: a server item (sftp://…) becomes a made-up local name with its extension, so it gets
    /// its type's icon and the shell never parses a server address (which could start a URL handler).
    /// </summary>
    public static string ShellPath(string path, bool isFolder) =>
        !Places.Location.IsRemote(path) ? path
        : Path.Combine(Path.GetTempPath(), isFolder ? "binder-remote-folder" : "binder-remote-item" + Path.GetExtension(path.TrimEnd('/')));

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
