using Binder.Core.Remote;

namespace Binder;

/// <summary>
/// Server files opened from this window: each local copy is watched, and a save (the file changed and is no longer being
/// written) is sent back through <see cref="Operations.OperationsController.SaveRemoteEditAsync"/>. Watching ends with
/// the window; the copies are removed after a day (<see cref="RemoteTemp"/>).
/// </summary>
public sealed partial class MainWindow
{
    private readonly List<(RemoteEdit Edit, FileSystemWatcher Watcher)> remoteEdits = [];

    private void WatchRemoteEdit(RemoteEdit edit)
    {
        string folder = Path.GetDirectoryName(edit.LocalFile)!, name = Path.GetFileName(edit.LocalFile);
        var watcher = new FileSystemWatcher(folder)
        {
            NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.Size,
            IncludeSubdirectories = false,
        };
        var timer = DispatcherQueue.CreateTimer();
        timer.Interval = TimeSpan.FromSeconds(1.5); // apps save in several writes, or write a temp file and rename it
        timer.IsRepeating = false;
        timer.Tick += (_, _) =>
        {
            if (!edit.LocalChanged) return;
            if (IsBeingWritten(edit.LocalFile)) { timer.Start(); return; }
            Fire(() => operations.SaveRemoteEditAsync(edit));
        };
        void Changed(string changedName)
        {
            if (string.Equals(changedName, name, StringComparison.OrdinalIgnoreCase)) DispatcherQueue.TryEnqueue(() => { timer.Stop(); timer.Start(); });
        }
        watcher.Changed += (_, e) => Changed(e.Name ?? "");
        watcher.Created += (_, e) => Changed(e.Name ?? "");
        watcher.Renamed += (_, e) => Changed(e.Name ?? "");
        watcher.EnableRaisingEvents = true;
        remoteEdits.Add((edit, watcher));
        if (remoteEdits.Count == 1) Closed += (_, _) => { foreach (var (_, w) in remoteEdits) w.Dispose(); remoteEdits.Clear(); };
    }

    private static bool IsBeingWritten(string file)
    {
        try { using var _ = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read); return false; }
        catch (IOException) { return true; }
        catch (UnauthorizedAccessException) { return false; }
    }
}
