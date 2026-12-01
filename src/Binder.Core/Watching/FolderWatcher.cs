namespace Binder.Core.Watching;

/// <summary>
/// Watches a set of folders and raises <see cref="Changed"/> once per burst of changes in any of them,
/// including when a watched folder (or one of its ancestors) is deleted or renamed.
/// <para>
/// It never holds a handle inside the watched folders: NTFS refuses to rename or move a folder while any
/// handle is open beneath it, so per-folder watchers would stop other programs renaming a parent of the
/// folder on screen. Instead, fixed drives get one recursive watcher on the drive root (filtered to the
/// watched folders), and removable/network drives are polled, so USB sticks can still be ejected.
/// </para>
/// Raised on a background thread.
/// </summary>
public sealed class FolderWatcher : IDisposable
{
    private static readonly StringComparer Paths = StringComparer.OrdinalIgnoreCase;
    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(2);

    private readonly TimeSpan debounce;
    private readonly object gate = new();
    private readonly Dictionary<string, FileSystemWatcher> rootWatchers = new(Paths);
    private volatile HashSet<string> watched = new(Paths);
    private Dictionary<string, (bool Exists, DateTime Written)> polled = new(Paths);
    private readonly Timer pollTimer;
    private Timer? debounceTimer;
    private int polling;
    private bool disposed;

    public event Action? Changed;

    public FolderWatcher(TimeSpan debounce)
    {
        this.debounce = debounce;
        pollTimer = new Timer(_ => Poll(), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
    }

    public void Watch(IEnumerable<string> folders)
    {
        lock (gate)
        {
            if (disposed) return;
            var set = new HashSet<string>(folders.Select(Normalize), Paths);
            var fixedRoots = new HashSet<string>(Paths);
            var poll = new Dictionary<string, (bool, DateTime)>(Paths);
            foreach (var folder in set)
            {
                string? root = Path.GetPathRoot(folder);
                if (root is not null && IsFixed(root)) fixedRoots.Add(root);
                else poll[folder] = polled.TryGetValue(folder, out var known) ? known : Signature(folder);
            }

            foreach (var root in rootWatchers.Keys.Where(r => !fixedRoots.Contains(r)).ToList())
            {
                rootWatchers[root].Dispose();
                rootWatchers.Remove(root);
            }
            foreach (var root in fixedRoots.Where(r => !rootWatchers.ContainsKey(r)))
                if (CreateRootWatcher(root) is { } w) rootWatchers[root] = w;

            watched = set;
            polled = poll;
            pollTimer.Change(poll.Count > 0 ? PollInterval : Timeout.InfiniteTimeSpan, poll.Count > 0 ? PollInterval : Timeout.InfiniteTimeSpan);
        }
    }

    private static string Normalize(string path) => path.Length > 3 ? path.TrimEnd('\\') : path;

    private static bool IsFixed(string root)
    {
        try { return new DriveInfo(root).DriveType == DriveType.Fixed; }
        catch (ArgumentException) { return false; } // UNC share
    }

    private FileSystemWatcher? CreateRootWatcher(string root)
    {
        var w = new FileSystemWatcher(root)
        {
            IncludeSubdirectories = true,
            InternalBufferSize = 64 * 1024,
            NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.Size
                         | NotifyFilters.LastWrite | NotifyFilters.Attributes,
        };
        w.Created += (_, e) => { if (Relevant(e.FullPath, ancestors: false)) Poke(); };
        w.Changed += (_, e) => { if (Relevant(e.FullPath, ancestors: false)) Poke(); };
        // Only removing or renaming an ancestor affects a watched folder; its timestamp changing does not.
        w.Deleted += (_, e) => { if (Relevant(e.FullPath, ancestors: true)) Poke(); };
        w.Renamed += (_, e) => { if (Relevant(e.FullPath, ancestors: true) || Relevant(e.OldFullPath, ancestors: true)) Poke(); };
        w.Error += (_, _) => Poke(); // buffer overflow: we may have missed something, refresh
        try
        {
            w.EnableRaisingEvents = true;
            return w;
        }
        catch (Exception e) when (e is IOException or ArgumentException or UnauthorizedAccessException)
        {
            w.Dispose();
            return null;
        }
    }

    /// <summary>A change directly inside a watched folder, to a watched folder itself, or (optionally) to an ancestor.</summary>
    private bool Relevant(string path, bool ancestors)
    {
        var set = watched;
        if (set.Count == 0) return false;
        path = Normalize(path);
        if (set.Contains(path) || (Path.GetDirectoryName(path) is { } dir && set.Contains(dir))) return true;
        if (!ancestors) return false;
        string prefix = path + "\\";
        foreach (var w in set) if (w.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    private static (bool Exists, DateTime Written) Signature(string folder)
    {
        try { return Directory.Exists(folder) ? (true, Directory.GetLastWriteTimeUtc(folder)) : (false, default); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return (false, default); }
    }

    // Folder modification time changes when entries are added, removed or renamed; no handle is kept open.
    private void Poll()
    {
        if (Interlocked.Exchange(ref polling, 1) == 1) return;
        try
        {
            var snapshot = polled;
            bool changed = false;
            foreach (var folder in snapshot.Keys.ToList())
            {
                var now = Signature(folder);
                if (now != snapshot[folder]) { snapshot[folder] = now; changed = true; }
            }
            if (changed) Poke();
        }
        finally { Volatile.Write(ref polling, 0); }
    }

    private void Poke()
    {
        lock (gate)
        {
            if (disposed) return;
            debounceTimer ??= new Timer(_ => Changed?.Invoke());
            debounceTimer.Change(debounce, Timeout.InfiniteTimeSpan);
        }
    }

    public void Dispose()
    {
        lock (gate)
        {
            disposed = true;
            foreach (var w in rootWatchers.Values) w.Dispose();
            rootWatchers.Clear();
            pollTimer.Dispose();
            debounceTimer?.Dispose();
        }
    }
}
