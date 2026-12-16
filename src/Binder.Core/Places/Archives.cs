using System.Diagnostics;
using System.Formats.Tar;
using System.IO.Compression;

namespace Binder.Core.Places;

/// <summary>The archive kinds <see cref="Archives.CreateAsync"/> can write.</summary>
public enum ArchiveFormat { Zip, SevenZip, TarGz }

/// <summary>
/// Extract and create archives: ZIP, tar, tar.gz and .gz with .NET, everything else (7z, RAR, bz2, xz…) through
/// Windows' own tar.exe (bsdtar). Extracting always makes a new folder and creating always writes a new
/// archive: nothing is merged or overwritten.
/// </summary>
/// <remarks>
/// Windows' bsdtar crashes on, or skips, names outside the ANSI code page (emoji, CJK on a Western system),
/// so it's used only for the formats .NET can't handle; for those, such names fail with an IOException.
/// </remarks>
public static class Archives
{
    // Longest first, so "a.tar.gz" loses ".tar.gz" rather than just ".gz".
    private static readonly string[] Extensions =
        [".tar.gz", ".tar.bz2", ".tar.xz", ".zip", ".7z", ".rar", ".tar", ".tgz", ".gz", ".bz2", ".xz"];

    private const int AccessViolation = unchecked((int)0xC0000005);

    private static readonly Dictionary<ArchiveFormat, bool> CanCreateCache = new();

    /// <summary>Windows' bsdtar; Git's GNU tar earlier on PATH can't read 7z or ZIP, so never rely on PATH.</summary>
    internal static string TarPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "tar.exe");

    /// <summary>True for .zip .7z .rar .tar .tgz .gz .bz2 .xz and .tar.gz/.tar.bz2/.tar.xz (case ignored).</summary>
    public static bool IsArchive(string path) => ArchiveExtension(Path.GetFileName(path)) is not null;

    private static string? ArchiveExtension(string name)
    {
        foreach (var ext in Extensions)
            if (name.Length > ext.Length && name.EndsWith(ext, StringComparison.OrdinalIgnoreCase)) return ext;
        return null;
    }

    /// <summary>The new folder <see cref="ExtractAsync"/> would make for this archive: beside it, named after it
    /// ("photos.tar.gz" → "photos"), or "photos 2"… when that is taken.</summary>
    public static string ExtractFolderFor(string archive)
    {
        archive = Path.GetFullPath(archive);
        string name = Path.GetFileName(archive);
        string? ext = ArchiveExtension(name);
        string stem = ext is not null ? name[..^ext.Length] : Path.GetFileNameWithoutExtension(name);
        string parent = Path.GetDirectoryName(archive)!;
        string folder = Path.Combine(parent, stem);
        for (int n = 2; Path.Exists(folder); n++) folder = Path.Combine(parent, $"{stem} {n}");
        return folder;
    }

    /// <summary>
    /// Extracts into a new folder next to the archive named after it ("photos.tar.gz" → "photos", or "photos 2"
    /// when that's taken). Entries that would land outside the folder are refused.
    /// </summary>
    /// <returns>The new folder.</returns>
    /// <exception cref="IOException">The archive couldn't be read (for tar.exe, the message is its own). The half-made folder is removed.</exception>
    public static async Task<string> ExtractAsync(string archive, CancellationToken ct)
    {
        archive = Path.GetFullPath(archive);
        string name = Path.GetFileName(archive);
        string? ext = ArchiveExtension(name);
        string stem = ext is not null ? name[..^ext.Length] : Path.GetFileNameWithoutExtension(name);
        string folder = ExtractFolderFor(archive);
        Directory.CreateDirectory(folder);

        try
        {
            switch (ext?.ToLowerInvariant())
            {
                case ".zip":
                    await Task.Run(() => ExtractZip(archive, folder, ct), ct);
                    break;
                case ".tar" or ".tgz" or ".tar.gz":
                    await ExtractTarAsync(archive, folder, gzip: ext != ".tar", ct);
                    break;
                case ".gz":
                    // bsdtar would read a plain .gz as an mtree listing and make files named after its lines.
                    await ExtractGzAsync(archive, folder, stem, ct);
                    break;
                default:
                    // No -P: bsdtar then refuses absolute paths and ".." entries.
                    await RunTarAsync(["-x", "-f", archive, "-C", folder], ct);
                    break;
            }
            await Task.Run(() => MarkOfTheWeb.CopyToFolder(archive, folder), ct);
            return folder;
        }
        catch (Exception e) when (e is InvalidDataException or NotSupportedException)
        {
            DeleteFolder(folder);
            throw new IOException($"“{name}” can't be extracted: {e.Message}", e);
        }
        catch
        {
            DeleteFolder(folder);
            throw;
        }
    }

    private static void DeleteFolder(string folder)
    {
        try { Directory.Delete(folder, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    private static void ExtractZip(string archive, string folder, CancellationToken ct)
    {
        string root = Path.TrimEndingDirectorySeparator(folder) + Path.DirectorySeparatorChar;
        using var zip = ZipFile.OpenRead(archive);
        foreach (var entry in zip.Entries)
        {
            ct.ThrowIfCancellationRequested();
            string target = Path.GetFullPath(Path.Combine(folder, entry.FullName));
            if (!target.StartsWith(root, StringComparison.OrdinalIgnoreCase) && !string.Equals(target + Path.DirectorySeparatorChar, root, StringComparison.OrdinalIgnoreCase))
                throw new IOException($"“{entry.FullName}” would be extracted outside the folder.");
            if (entry.FullName.EndsWith('/') || entry.FullName.EndsWith('\\'))
            {
                Directory.CreateDirectory(target);
                continue;
            }
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            entry.ExtractToFile(target, overwrite: false);
        }
    }

    private static async Task ExtractTarAsync(string archive, string folder, bool gzip, CancellationToken ct)
    {
        await using var file = new FileStream(archive, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, useAsync: true);
        await using Stream data = gzip ? new GZipStream(file, CompressionMode.Decompress) : file;
        // Refuses entries (and link targets) outside the folder.
        await TarFile.ExtractToDirectoryAsync(data, folder, overwriteFiles: false, ct);
    }

    /// <summary>A .gz holds one file: a tar (extracted as such) or anything else (kept as "&lt;stem&gt;").</summary>
    private static async Task ExtractGzAsync(string archive, string folder, string stem, CancellationToken ct)
    {
        string temp = Path.Combine(folder, $".binder-{Guid.NewGuid():N}.tmp");
        await using (var file = new FileStream(archive, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, useAsync: true))
        await using (var gzip = new GZipStream(file, CompressionMode.Decompress))
        await using (var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, useAsync: true))
            await gzip.CopyToAsync(output, ct);

        if (IsTar(temp))
        {
            await using (var data = new FileStream(temp, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, useAsync: true))
                await TarFile.ExtractToDirectoryAsync(data, folder, overwriteFiles: false, ct);
            File.Delete(temp);
        }
        else
        {
            File.Move(temp, Path.Combine(folder, stem));
        }
    }

    /// <summary>True when the file has a ustar/pax/GNU tar header ("ustar" at byte 257).</summary>
    private static bool IsTar(string path)
    {
        var header = new byte[262];
        using var fs = File.OpenRead(path);
        return fs.ReadAtLeast(header, header.Length, throwOnEndOfStream: false) == header.Length
            && header.AsSpan(257, 5).SequenceEqual("ustar"u8);
    }

    /// <summary>Whether <paramref name="format"/> can be written here; 7z depends on this Windows' tar.exe (checked once by trying it).</summary>
    public static bool CanCreate(ArchiveFormat format)
    {
        if (format != ArchiveFormat.SevenZip) return true;
        lock (CanCreateCache)
        {
            if (!CanCreateCache.TryGetValue(format, out bool can))
                CanCreateCache[format] = can = ProbeSevenZip();
            return can;
        }
    }

    private static bool ProbeSevenZip()
    {
        if (!File.Exists(TarPath)) return false;
        string dir = Path.Combine(Path.GetTempPath(), "binder-tar-probe-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(dir);
            File.WriteAllText(Path.Combine(dir, "probe.txt"), "probe");
            string archive = Path.Combine(dir, "probe.7z");
            // Waited on a pool thread: blocking on it from the UI thread would otherwise deadlock (its awaits
            // would wait for the very thread that's blocked).
            Task.Run(() => RunTarAsync(["--format", "7zip", "-c", "-f", archive, "-C", dir, "probe.txt"], CancellationToken.None))
                .GetAwaiter().GetResult();
            return new FileInfo(archive).Length > 0;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            return false;
        }
        finally
        {
            DeleteFolder(dir);
        }
    }

    /// <summary>
    /// Writes a new archive of <paramref name="items"/>, which must all sit in one folder; inside the archive
    /// they keep their own names as the top level.
    /// </summary>
    /// <exception cref="IOException"><paramref name="destination"/> exists, or writing failed (nothing is left behind).</exception>
    /// <exception cref="NotSupportedException">This Windows' tar can't write 7z (see <see cref="CanCreate"/>).</exception>
    public static async Task CreateAsync(IReadOnlyList<string> items, string destination, ArchiveFormat format, CancellationToken ct)
    {
        if (items.Count == 0) throw new ArgumentException("Nothing to archive.", nameof(items));
        destination = Path.GetFullPath(destination);
        if (Path.Exists(destination)) throw new IOException($"“{Path.GetFileName(destination)}” already exists.");

        string? parent = null;
        var names = new List<string>();
        foreach (var item in items)
        {
            string full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(item));
            string dir = Path.GetDirectoryName(full) ?? throw new ArgumentException($"Can't archive a drive root: {item}", nameof(items));
            parent ??= dir;
            if (!string.Equals(parent, dir, StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("Every item must be in the same folder.", nameof(items));
            names.Add(Path.GetFileName(full));
        }

        if (!CanCreate(format)) throw new NotSupportedException("This version of Windows can't create 7z archives.");

        bool created = false;
        try
        {
            if (format == ArchiveFormat.SevenZip)
            {
                // bsdtar reads "-x" as an option and "@x" as "copy the entries of archive x": keep such names literal.
                var args = names.Select(n => n.StartsWith('-') || n.StartsWith('@') ? "./" + n : n);
                created = true; // tar creates it; a failed run may leave a partial file
                await RunTarAsync(["--format", "7zip", "-c", "-f", destination, "-C", parent!, .. args], ct);
                return;
            }

            // CreateNew: never replace a file that appeared since the check above.
            await using var file = new FileStream(destination, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 81920, useAsync: true);
            created = true;
            var entries = Entries(parent!, names);
            if (format == ArchiveFormat.Zip) await Task.Run(() => WriteZip(file, entries, ct), ct);
            else await WriteTarGzAsync(file, entries, ct);
        }
        catch (Exception e) when (created)
        {
            try { File.Delete(destination); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            if (e is UnauthorizedAccessException) throw new IOException(e.Message, e);
            throw;
        }
    }

    /// <summary>Every file and folder to store, with its name inside the archive ("photos/nested/deep.txt").</summary>
    private static List<(string Path, string Entry, bool IsFolder)> Entries(string parent, List<string> names)
    {
        var list = new List<(string, string, bool)>();
        foreach (var name in names)
        {
            string path = Path.Combine(parent, name);
            if (!Directory.Exists(path))
            {
                list.Add((path, name, false));
                continue;
            }
            list.Add((path, name, true));
            foreach (var inner in Directory.EnumerateFileSystemEntries(path, "*", SearchOption.AllDirectories))
                list.Add((inner, Path.GetRelativePath(parent, inner).Replace('\\', '/'), Directory.Exists(inner)));
        }
        return list;
    }

    private static void WriteZip(Stream file, List<(string Path, string Entry, bool IsFolder)> entries, CancellationToken ct)
    {
        using var zip = new ZipArchive(file, ZipArchiveMode.Create, leaveOpen: true);
        foreach (var (path, entry, isFolder) in entries)
        {
            ct.ThrowIfCancellationRequested();
            if (isFolder) zip.CreateEntry(entry + "/");
            else zip.CreateEntryFromFile(path, entry, CompressionLevel.Optimal);
        }
    }

    private static async Task WriteTarGzAsync(Stream file, List<(string Path, string Entry, bool IsFolder)> entries, CancellationToken ct)
    {
        await using var gzip = new GZipStream(file, CompressionLevel.Optimal, leaveOpen: true);
        await using var tar = new TarWriter(gzip, TarEntryFormat.Pax, leaveOpen: true);
        foreach (var (path, entry, _) in entries)
            await tar.WriteEntryAsync(path, entry, ct);
    }

    /// <summary>Runs tar.exe hidden; a non-zero exit becomes an IOException carrying tar's stderr.</summary>
    private static async Task RunTarAsync(IEnumerable<string> args, CancellationToken ct)
    {
        var psi = new ProcessStartInfo(TarPath)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (var a in args) psi.ArgumentList.Add(a);

        using var process = Process.Start(psi) ?? throw new IOException("Couldn't start tar.exe.");
        var stdout = process.StandardOutput.ReadToEndAsync(CancellationToken.None);
        var stderr = process.StandardError.ReadToEndAsync(CancellationToken.None);
        try
        {
            await process.WaitForExitAsync(ct);
        }
        catch (OperationCanceledException)
        {
            try { process.Kill(entireProcessTree: true); } catch (InvalidOperationException) { } catch (System.ComponentModel.Win32Exception) { }
            await process.WaitForExitAsync(CancellationToken.None);
            throw;
        }
        await stdout;
        string error = (await stderr).Trim();
        if (process.ExitCode == 0) return;
        if (process.ExitCode == AccessViolation && error.Length == 0)
            error = "tar.exe stopped unexpectedly; some names may use characters it can't handle.";
        throw new IOException(error.Length > 0 ? error : $"tar.exe failed (exit code {process.ExitCode}).");
    }
}
