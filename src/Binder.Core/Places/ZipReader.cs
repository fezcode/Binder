using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using Binder.Core.Model;
using Binder.Core.Operations;
using Binder.Core.Shell;

namespace Binder.Core.Places;

/// <summary>Browses a .zip file like a folder (read-only) and extracts from it into new places only.</summary>
public static class ZipReader
{
    private static readonly KindProvider Kinds = new();

    /// <summary>The direct children of <paramref name="inner"/> ("" = the archive root; "a/b" = a folder inside).</summary>
    public static ReadResult Read(string zipFile, string inner)
    {
        string prefix = inner.Length == 0 ? "" : inner.TrimEnd('/') + "/";
        try
        {
            using var archive = ZipFile.OpenRead(zipFile);
            var files = new Dictionary<string, FileEntry>(StringComparer.OrdinalIgnoreCase);
            var folders = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
            foreach (var e in archive.Entries)
            {
                string name = e.FullName.Replace('\\', '/');
                if (!name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) continue;
                string rest = name[prefix.Length..];
                if (rest.Length == 0) continue;
                int slash = rest.IndexOf('/');
                if (slash >= 0)
                {
                    // Either an explicit folder entry ("docs/") or a file deeper down: its first segment is a folder here.
                    string folder = rest[..slash];
                    if (folder.Length > 0 && !folders.ContainsKey(folder)) folders[folder] = e.LastWriteTime.LocalDateTime;
                }
                else
                {
                    files[rest] = new FileEntry(Child(zipFile, prefix + rest), rest, false, e.Length, e.LastWriteTime.LocalDateTime,
                        Kinds.KindOf(rest, false), false);
                }
            }
            var entries = folders.Select(f => new FileEntry(Child(zipFile, prefix + f.Key), f.Key, true, null, f.Value, "Folder", false))
                .Concat(files.Values.Where(f => !folders.ContainsKey(f.Name)))
                .ToList();
            return new ReadResult(entries, ReadStatus.Ok);
        }
        catch (Exception e) when (e is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            return ReadResult.Failed($"Couldn't read this archive: {e.Message}");
        }
    }

    private static string Child(string zipFile, string innerPath) => Path.Combine(zipFile, innerPath.Replace('/', '\\'));

    /// <summary>Binder's folder for files opened from archives.</summary>
    public static string TempRoot { get; } = Path.Combine(Path.GetTempPath(), "Binder", "zip");

    /// <summary>Removes copies opened from archives longer ago than <paramref name="maxAge"/> (in use ones are skipped).</summary>
    /// <returns>How many copies were removed.</returns>
    public static int CleanTemp(string root, TimeSpan maxAge)
    {
        int removed = 0;
        try
        {
            if (!Directory.Exists(root)) return 0;
            foreach (var dir in Directory.EnumerateDirectories(root))
            {
                if (DateTime.UtcNow - Directory.GetLastWriteTimeUtc(dir) < maxAge) continue;
                try { Directory.Delete(dir, recursive: true); removed++; }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } // still open in an app
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return removed;
    }

    /// <summary>Extracts one file from a ZIP location to Binder's temp folder (for opening) and returns its path.</summary>
    public static Task<string> ExtractForOpenAsync(string zipLocation, CancellationToken ct) => Task.Run(() =>
    {
        var (zip, inner) = Location.SplitZip(zipLocation) ?? throw new FileNotFoundException("Not inside an archive.", zipLocation);
        string key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(zip.ToLowerInvariant() + "|" + inner)))[..16];
        string folder = Path.Combine(TempRoot, key);
        Directory.CreateDirectory(folder);
        Directory.SetLastWriteTimeUtc(folder, DateTime.UtcNow); // freshly used: keep it through cleanup
        string target = Path.Combine(folder, Path.GetFileName(inner.Replace('/', '\\')));
        using var archive = ZipFile.OpenRead(zip);
        var entry = archive.Entries.FirstOrDefault(e => string.Equals(e.FullName.Replace('\\', '/'), inner, StringComparison.OrdinalIgnoreCase))
                    ?? throw new FileNotFoundException("That item isn't in the archive.", zipLocation);
        ct.ThrowIfCancellationRequested();
        entry.ExtractToFile(target, overwrite: true); // Binder's own temp copy, never a user file
        CopyZone(zip, [target]);
        return target;
    }, ct);

    /// <summary>Extracts the whole archive into a new folder next to it ("pack", or "pack (2)" if taken).</summary>
    public static Task<string> ExtractAllAsync(string zipFile, CancellationToken ct) => Task.Run(() =>
    {
        string parent = Path.GetDirectoryName(zipFile)!;
        string name = Names.NewItemName(Path.GetFileNameWithoutExtension(zipFile), "", n => Path.Exists(Path.Combine(parent, n)));
        string folder = Path.Combine(parent, name);
        ct.ThrowIfCancellationRequested();
        ZipFile.ExtractToDirectory(zipFile, folder); // rejects entries that would escape the folder
        CopyZone(zipFile, Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories));
        return folder;
    }, ct);

    /// <summary>
    /// Mark-of-the-Web: files from a downloaded archive carry its Zone.Identifier, as Explorer does, so SmartScreen
    /// and Office Protected View still warn when they are opened.
    /// </summary>
    private static void CopyZone(string zipFile, IEnumerable<string> files)
    {
        string zone;
        try { zone = File.ReadAllText(zipFile + ":Zone.Identifier"); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException) { return; }
        foreach (var file in files)
        {
            try { File.WriteAllText(file + ":Zone.Identifier", zone); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException) { }
        }
    }
}
