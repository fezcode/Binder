using System.IO.Compression;

namespace Binder.Core.Operations;

/// <summary>Compress to ZIP: writes one new archive next to the items; the items themselves are only read.</summary>
public static class ZipMaker
{
    /// <returns>The path of the new archive: "&lt;name&gt;.zip" for one item, "Archive.zip" for several, never overwriting.</returns>
    public static Task<string> CreateAsync(IReadOnlyList<string> sources, string destinationFolder, IProgress<OpProgress>? progress, CancellationToken ct) =>
        Task.Run(() => Create(sources, destinationFolder, progress, ct), ct);

    private static string Create(IReadOnlyList<string> sources, string destinationFolder, IProgress<OpProgress>? progress, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        string baseName = sources.Count == 1
            ? (Directory.Exists(sources[0]) ? Path.GetFileName(sources[0].TrimEnd('\\')) : Path.GetFileNameWithoutExtension(sources[0]))
            : "Archive";
        string name = Names.NewItemName(baseName, ".zip", n => Path.Exists(Path.Combine(destinationFolder, n)));
        string zip = Path.Combine(destinationFolder, name);

        // Every file to add with its name inside the archive (folders keep their own name as the top level).
        var entries = new List<(string File, string Entry)>();
        foreach (var source in sources)
        {
            if (Directory.Exists(source))
            {
                string parent = Path.GetDirectoryName(source.TrimEnd('\\'))!;
                foreach (var f in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
                    entries.Add((f, Path.GetRelativePath(parent, f).Replace('\\', '/')));
            }
            else
            {
                entries.Add((source, Path.GetFileName(source)));
            }
        }

        try
        {
            using (var archive = ZipFile.Open(zip, ZipArchiveMode.Create))
            {
                for (int i = 0; i < entries.Count; i++)
                {
                    ct.ThrowIfCancellationRequested();
                    archive.CreateEntryFromFile(entries[i].File, entries[i].Entry, CompressionLevel.Optimal);
                    progress?.Report(new OpProgress(i + 1, entries.Count, i + 1, entries.Count, Path.GetFileName(entries[i].File)));
                }
            }
            return zip;
        }
        catch
        {
            // Never leave a half-written archive behind (cancelled, unreadable file, disk full…).
            try { File.Delete(zip); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            throw;
        }
    }
}
