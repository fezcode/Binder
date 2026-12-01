namespace Binder.Core.Watching;

/// <summary>
/// Watches a set of folders (non-recursive each) and raises <see cref="Changed"/> once per burst of changes.
/// Also notices when a watched folder itself is deleted or renamed. Raised on a thread-pool thread.
/// </summary>
public sealed class FolderWatcher(TimeSpan debounce) : IDisposable
{
    private readonly object gate = new();
    private readonly List<FileSystemWatcher> watchers = [];
    private Timer? timer;
    private bool disposed;

    public event Action? Changed;

    public void Watch(IEnumerable<string> folders)
    {
        lock (gate)
        {
            if (disposed) return;
            DisposeWatchers();
            foreach (var folder in folders.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                if (!Directory.Exists(folder)) continue;
                Add(new FileSystemWatcher(folder)
                {
                    NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.Size
                                 | NotifyFilters.LastWrite | NotifyFilters.Attributes,
                });
                // The folder's own deletion/rename is reported to its parent, not to itself.
                if (Path.GetDirectoryName(folder) is { } parent && Directory.Exists(parent))
                    Add(new FileSystemWatcher(parent, Path.GetFileName(folder)) { NotifyFilter = NotifyFilters.DirectoryName });
            }
        }
    }

    private void Add(FileSystemWatcher w)
    {
        w.Created += OnEvent;
        w.Deleted += OnEvent;
        w.Changed += OnEvent;
        w.Renamed += OnEvent;
        w.Error += (_, _) => Poke();
        try
        {
            w.EnableRaisingEvents = true;
            watchers.Add(w);
        }
        catch (Exception e) when (e is IOException or ArgumentException or UnauthorizedAccessException)
        {
            w.Dispose();
        }
    }

    private void OnEvent(object sender, FileSystemEventArgs e) => Poke();

    private void Poke()
    {
        lock (gate)
        {
            if (disposed) return;
            timer ??= new Timer(_ => Changed?.Invoke());
            timer.Change(debounce, Timeout.InfiniteTimeSpan);
        }
    }

    private void DisposeWatchers()
    {
        foreach (var w in watchers)
        {
            w.EnableRaisingEvents = false;
            w.Dispose();
        }
        watchers.Clear();
        timer?.Change(Timeout.Infinite, Timeout.Infinite);
    }

    public void Dispose()
    {
        lock (gate)
        {
            disposed = true;
            DisposeWatchers();
            timer?.Dispose();
        }
    }
}
