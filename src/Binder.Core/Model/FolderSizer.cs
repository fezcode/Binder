using System.Collections.Concurrent;

namespace Binder.Core.Model;

/// <summary>"Calculate all sizes": total bytes of the files below a folder.</summary>
public static class FolderSizer
{
    private static readonly EnumerationOptions Strict = new() { IgnoreInaccessible = false, AttributesToSkip = 0, RecurseSubdirectories = false };
    private static readonly EnumerationOptions Lenient = new() { IgnoreInaccessible = true, AttributesToSkip = 0, RecurseSubdirectories = false };

    /// <summary>
    /// Sums the lengths of every file below <paramref name="folder"/> on a background thread. Junctions, symbolic links and
    /// other reparse-point folders below it are not followed (so a junction loop can't recurse forever); inaccessible
    /// subfolders are skipped. Null if <paramref name="folder"/> itself can't be read. Throws
    /// <see cref="OperationCanceledException"/> when <paramref name="ct"/> is cancelled.
    /// </summary>
    public static Task<long?> SizeAsync(string folder, CancellationToken ct)
        => Task.Run(() => Size(folder, ct), ct);

    private static long? Size(string folder, CancellationToken ct)
    {
        long total = 0;
        var pending = new Stack<DirectoryInfo>();
        try
        {
            var root = new DirectoryInfo(folder);
            total += SumOne(root, Strict, pending, ct);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException or ArgumentException)
        {
            return null;
        }

        while (pending.Count > 0)
        {
            ct.ThrowIfCancellationRequested();
            var dir = pending.Pop();
            try { total += SumOne(dir, Lenient, pending, ct); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException) { }
        }
        return total;
    }

    private static long SumOne(DirectoryInfo dir, EnumerationOptions options, Stack<DirectoryInfo> pending, CancellationToken ct)
    {
        long sum = 0;
        int seen = 0;
        foreach (var info in dir.EnumerateFileSystemInfos("*", options))
        {
            if ((++seen & 0x3FF) == 0) ct.ThrowIfCancellationRequested();
            if (info is DirectoryInfo sub)
            {
                // Links aren't followed (a junction loop would never end); OneDrive folders, also reparse points, are.
                if (!Binder.Core.Places.FileSearch.IsLink(sub)) pending.Push(sub);
            }
            else if (info is FileInfo file)
            {
                sum += file.Length;
            }
        }
        return sum;
    }
}

/// <summary>Thread-safe cache of calculated folder sizes. Paths compare case-insensitively, trailing backslash ignored.</summary>
public sealed class FolderSizeCache
{
    private readonly ConcurrentDictionary<string, long?> _sizes = new(StringComparer.OrdinalIgnoreCase);

    public bool TryGet(string folder, out long? size) => _sizes.TryGetValue(Key(folder), out size);

    public void Set(string folder, long? size) => _sizes[Key(folder)] = size;

    /// <summary>Something at <paramref name="path"/> changed: drop it and every ancestor folder (their totals include it).</summary>
    public void Invalidate(string path)
    {
        for (string? p = Key(path); !string.IsNullOrEmpty(p); p = Path.GetDirectoryName(p))
            _sizes.TryRemove(Key(p), out _);
    }

    private static string Key(string path) => Path.TrimEndingDirectorySeparator(path);
}
