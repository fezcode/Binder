using System.Security.Principal;
using System.Text;

namespace Binder.Core.Operations;

/// <summary>One recycled item: its $I record (original path, time) and the $R item holding the content.</summary>
public sealed record RecycledItem(string OriginalPath, DateTime DeletedUtc, string InfoFile, string DataPath);

/// <summary>
/// Finds and restores items in the Recycle Bin by reading Windows' own records
/// (<c>&lt;drive&gt;\$Recycle.Bin\&lt;user SID&gt;\$I…</c>). Moving items back still goes through IFileOperation.
/// </summary>
public static class RecycleBin
{
    /// <summary>
    /// Whether Windows keeps a Recycle Bin for this location (local fixed drives). On network shares and most
    /// removable drives a "recycle" silently becomes a permanent delete, so Binder must ask first.
    /// </summary>
    public static bool CanRecycle(string path)
    {
        if (path.StartsWith(@"\\?\", StringComparison.Ordinal)) path = path[4..];
        if (path.StartsWith(@"\\", StringComparison.Ordinal)) return false; // UNC share
        try { return Path.GetPathRoot(path) is { Length: > 0 } root && new DriveInfo(root).DriveType == DriveType.Fixed; }
        catch (ArgumentException) { return false; }
    }

    /// <summary>Recycled items that came from <paramref name="originalPath"/>, deleted at or after the time, newest first.</summary>
    public static IReadOnlyList<RecycledItem> Find(string originalPath, DateTime deletedAfterUtc)
    {
        string? root = Path.GetPathRoot(originalPath);
        if (root is null) return [];
        string bin = Path.Combine(root, "$Recycle.Bin", WindowsIdentity.GetCurrent().User!.Value);
        if (!Directory.Exists(bin)) return [];
        var found = new List<RecycledItem>();
        foreach (var info in Directory.EnumerateFiles(bin, "$I*"))
        {
            if (Parse(info) is not { } item) continue;
            if (string.Equals(item.OriginalPath.TrimEnd('\\'), originalPath.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)
                && item.DeletedUtc >= deletedAfterUtc)
                found.Add(item);
        }
        return found.OrderByDescending(i => i.DeletedUtc).ToList();
    }

    /// <summary>Every item in the current user's Recycle Bin on every fixed drive, newest first.</summary>
    public static IReadOnlyList<RecycledItem> All()
    {
        var items = new List<RecycledItem>();
        string sid = WindowsIdentity.GetCurrent().User!.Value;
        foreach (var d in DriveInfo.GetDrives())
        {
            try
            {
                if (d.DriveType != DriveType.Fixed || !d.IsReady) continue;
                string bin = Path.Combine(d.Name, "$Recycle.Bin", sid);
                if (!Directory.Exists(bin)) continue;
                foreach (var info in Directory.EnumerateFiles(bin, "$I*"))
                    if (Parse(info) is { } item) items.Add(item);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
        return items.OrderByDescending(i => i.DeletedUtc).ToList();
    }

    /// <summary>The record for a $R item (how the Recycle Bin view identifies its rows).</summary>
    public static RecycledItem? FindByData(string dataPath)
    {
        string name = Path.GetFileName(dataPath.TrimEnd('\\'));
        if (!name.StartsWith("$R", StringComparison.OrdinalIgnoreCase)) return null;
        return Parse(Path.Combine(Path.GetDirectoryName(dataPath.TrimEnd('\\'))!, "$I" + name[2..]));
    }

    /// <summary>
    /// Moves the newest matching recycled item back to where it was. Returns the restored path, or null when
    /// nothing matched or the original name is taken (nothing is overwritten).
    /// </summary>
    public static async Task<string?> RestoreAsync(string originalPath, DateTime deletedAfterUtc)
    {
        var item = Find(originalPath, deletedAfterUtc).FirstOrDefault();
        return item is null ? null : await RestoreItemAsync(item);
    }

    /// <summary>Restores exactly this record. Null if its original place is taken (nothing is overwritten) or it failed.</summary>
    public static async Task<string?> RestoreItemAsync(RecycledItem item)
    {
        string originalPath = item.OriginalPath;
        if (Path.Exists(originalPath) || !Path.Exists(item.DataPath)) return null;
        string folder = Path.GetDirectoryName(originalPath)!;
        if (!Directory.Exists(folder) && !await CreateFoldersAsync(folder)) return null;

        var plan = new TransferPlan([new PlannedOp(TransferKind.Move, item.DataPath, folder, Path.GetFileName(originalPath), false)], null, []);
        var result = await ShellFileOperation.TransferAsync(plan, null, default);
        if (result.Failures.Count > 0 || !Path.Exists(originalPath)) return null;
        await ShellFileOperation.DeleteAsync([item.InfoFile], permanent: true, null, default);
        return originalPath;
    }

    /// <summary>Empties the Recycle Bin. Windows shows its own confirmation; nothing happens if the user says no.</summary>
    /// <summary>How many items are in the Recycle Bin, on every drive together, and their size. (0, 0) if Windows won't say.</summary>
    public static (long Items, long Bytes) Usage()
    {
        var info = new SHQUERYRBINFO { cbSize = (uint)System.Runtime.InteropServices.Marshal.SizeOf<SHQUERYRBINFO>() };
        return SHQueryRecycleBinW(null, ref info) == 0 ? (Math.Max(0, info.i64NumItems), Math.Max(0, info.i64Size)) : (0, 0);
    }

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct SHQUERYRBINFO { public uint cbSize; public long i64Size; public long i64NumItems; }

    [System.Runtime.InteropServices.DllImport("shell32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern int SHQueryRecycleBinW(string? rootPath, ref SHQUERYRBINFO info);

    public static void Empty(nint ownerWindow) => SHEmptyRecycleBinW(ownerWindow, null, 0);

    [System.Runtime.InteropServices.DllImport("shell32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern int SHEmptyRecycleBinW(nint hwnd, string? rootPath, uint flags);

    /// <summary>Permanently removes recycled items that came from <paramref name="originalPath"/> (used by tests).</summary>
    public static async Task PurgeAsync(string originalPath)
    {
        var paths = Find(originalPath, DateTime.MinValue).SelectMany(i => new[] { i.DataPath, i.InfoFile }).Where(Path.Exists).ToList();
        if (paths.Count > 0) await ShellFileOperation.DeleteAsync(paths, permanent: true, null, default);
    }

    // Recreates missing parent folders (Explorer does the same when restoring), via the shell.
    private static async Task<bool> CreateFoldersAsync(string folder)
    {
        string? parent = Path.GetDirectoryName(folder);
        if (parent is null) return false;
        if (!Directory.Exists(parent) && !await CreateFoldersAsync(parent)) return false;
        var r = await ShellFileOperation.NewItemAsync(parent, Path.GetFileName(folder), folderItem: true);
        return r.Failures.Count == 0 && Directory.Exists(folder);
    }

    /// <summary>$I format: version (8), size (8), deletion FILETIME (8), then v1: 260 UTF-16 chars; v2: length (4) + UTF-16 path.</summary>
    internal static RecycledItem? Parse(string infoFile)
    {
        try
        {
            byte[] b = File.ReadAllBytes(infoFile);
            if (b.Length < 24) return null;
            long version = BitConverter.ToInt64(b, 0);
            var deleted = DateTime.FromFileTimeUtc(BitConverter.ToInt64(b, 16));
            string path;
            if (version == 2)
            {
                int chars = BitConverter.ToInt32(b, 24);
                path = Encoding.Unicode.GetString(b, 28, Math.Min(chars * 2, b.Length - 28)).TrimEnd('\0');
            }
            else
            {
                path = Encoding.Unicode.GetString(b, 24, Math.Min(520, b.Length - 24)).TrimEnd('\0');
            }
            string data = Path.Combine(Path.GetDirectoryName(infoFile)!, "$R" + Path.GetFileName(infoFile)[2..]);
            return Path.Exists(data) ? new RecycledItem(path, deleted, infoFile, data) : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { return null; }
    }
}
