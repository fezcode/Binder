using System.Runtime.InteropServices;
using Binder.Core.Shell;
using static Binder.Core.Operations.OperationsInterop;

namespace Binder.Core.Operations;

/// <param name="DoneWork">Shell work units completed (roughly bytes); <paramref name="TotalWork"/> likewise.</param>
public sealed record OpProgress(long DoneWork, long TotalWork, int DoneItems, int TotalItems, string? CurrentName);

/// <param name="InUse">Another program holds it open (the app then says which one).</param>
public sealed record OpFailure(string Path, string Message, bool InUse = false);

/// <param name="Done">Each source and where it ended up (its new path), for undo and re-selection.</param>
public sealed record OpResult(bool Cancelled, IReadOnlyList<OpFailure> Failures, IReadOnlyList<(string From, string To)> Done)
{
    public static OpResult Empty { get; } = new(false, [], []);
}

/// <summary>
/// Runs file operations through the Windows shell's IFileOperation — Binder never moves bytes itself.
/// The shell's own progress and error UI is suppressed (Binder shows its own); a clash that appears while
/// copying still gets the stock Windows prompt, because copies never carry FOF_NOCONFIRMATION unless the
/// user explicitly chose Replace for that item.
/// </summary>
public static class ShellFileOperation
{
    private const uint QuietCopy = FOF_NOCONFIRMMKDIR | FOF_SILENT | FOF_NOERRORUI | FOFX_NOMINIMIZEBOX;

    /// <summary>Window that owns any stock prompt Windows shows (the app sets its main window).</summary>
    public static nint OwnerWindow { get; set; }

    /// <summary>Tests only: an unplanned clash becomes a renamed copy instead of a modal prompt.</summary>
    internal static bool RenameOnCollisionForTests { get; set; }

    public static Task<OpResult> TransferAsync(TransferPlan plan, IProgress<OpProgress>? progress, CancellationToken ct) =>
        TransferAsync(plan, progress, ct, permanentRemoveForTests: false);

    internal static async Task<OpResult> TransferAsync(TransferPlan plan, IProgress<OpProgress>? progress, CancellationToken ct, bool permanentRemoveForTests)
    {
        if (plan.Ops.Count == 0) return OpResult.Empty;
        var sink = new Sink(plan.Ops.Count, progress, ct, plan.Ops.Select(o => o.Source));
        uint extra = RenameOnCollisionForTests ? FOF_RENAMEONCOLLISION : 0;

        await RunAsync(() =>
        {
            // Items the user chose to Replace may overwrite without asking; everything else may not.
            Perform(sink, QuietCopy | extra, op => Queue(op, plan.Ops.Where(o => !o.Overwrite), sink));
            if (!sink.Cancelled) Perform(sink, QuietCopy | FOF_NOCONFIRMATION, op => Queue(op, plan.Ops.Where(o => o.Overwrite), sink));
        });

        if (!sink.Cancelled && plan.FoldersToRemoveAfterMove.Count > 0)
        {
            var empty = plan.FoldersToRemoveAfterMove.Where(f => Directory.Exists(f) && !Directory.EnumerateFileSystemEntries(f).Any()).ToList();
            if (empty.Count > 0) await DeleteAsync(empty, permanentRemoveForTests, null, default);
        }
        return sink.Result();
    }

    // Each item on its own: one that vanished or can't be resolved is reported and the rest still run.
    private static void Queue(IFileOperation op, IEnumerable<PlannedOp> ops, Sink sink)
    {
        foreach (var o in ops)
        {
            try
            {
                var item = Item(o.Source);
                var folder = Item(o.DestinationFolder);
                if (o.Kind == TransferKind.Copy) op.CopyItem(item, folder, o.NewName, null);
                else op.MoveItem(item, folder, o.NewName, null);
            }
            catch (Exception e) when (e is COMException or FileNotFoundException or DirectoryNotFoundException or ArgumentException or UnauthorizedAccessException)
            {
                sink.Fail(o.Source, Path.Exists(o.Source) ? Describe(e) : "It no longer exists.");
            }
        }
    }

    private static string Describe(Exception e) => e is COMException c ? ShellErrors.Describe(c.HResult) : e.Message;

    public static async Task<OpResult> RenameAsync(string path, string newName)
    {
        var sink = new Sink(1, null, default, [path]);
        await RunAsync(() => Perform(sink, QuietCopy | FOF_ALLOWUNDO, op => op.RenameItem(Item(path), newName, null)));
        return sink.Result();
    }

    public static async Task<OpResult> DeleteAsync(IReadOnlyList<string> paths, bool permanent, IProgress<OpProgress>? progress, CancellationToken ct)
    {
        if (paths.Count == 0) return OpResult.Empty;
        var sink = new Sink(paths.Count, progress, ct, paths);
        // Without a Recycle Bin, "recycling" would silently destroy the item: refuse it here; the app asks
        // the user before deleting such items permanently.
        var toDelete = permanent ? paths : paths.Where(RecycleBin.CanRecycle).ToList();
        foreach (var p in paths.Except(toDelete)) sink.Fail(p, "It can't be moved to the Recycle Bin here.");
        if (toDelete.Count == 0) return sink.Result();
        // FOF_WANTNUKEWARNING: an item too large for the bin gets Windows' "delete permanently?" prompt
        // instead of being destroyed silently.
        uint flags = FOF_NOCONFIRMATION | FOF_SILENT | FOF_NOERRORUI | FOFX_NOMINIMIZEBOX
                     | (permanent ? 0 : FOFX_RECYCLEONDELETE | FOF_ALLOWUNDO | FOF_WANTNUKEWARNING);
        await RunAsync(() => Perform(sink, flags, op =>
        {
            foreach (var p in toDelete)
            {
                try { op.DeleteItem(Item(p), null); }
                catch (Exception e) when (e is COMException or FileNotFoundException or ArgumentException or UnauthorizedAccessException)
                {
                    sink.Fail(p, Path.Exists(p) ? Describe(e) : "It no longer exists.");
                }
            }
        }));
        return sink.Result();
    }

    public static async Task<OpResult> NewItemAsync(string folder, string name, bool folderItem)
    {
        var sink = new Sink(1, null, default, null);
        await RunAsync(() => Perform(sink, QuietCopy, op =>
            op.NewItem(Item(folder), folderItem ? FILE_ATTRIBUTE_DIRECTORY : FILE_ATTRIBUTE_NORMAL, name, null, null)));
        return sink.Result();
    }

    // Each operation gets its own STA thread, so a long copy never holds up icon loading.
    private static async Task RunAsync(Action work)
    {
        using var thread = new ShellWorkers(1);
        await thread.RunAsync(() => { work(); return 0; });
    }

    private static void Perform(Sink sink, uint flags, Action<IFileOperation> queue)
    {
        var op = Create();
        try
        {
            op.SetOperationFlags(flags);
            if (OwnerWindow != 0) op.SetOwnerWindow(OwnerWindow);
            uint cookie = op.Advise(sink);
            try
            {
                try { queue(op); }
                catch (Exception e) when (e is COMException or FileNotFoundException or ArgumentException or UnauthorizedAccessException)
                {
                    sink.Fail("", e.Message); // an item could not even be resolved (vanished, path too long…)
                }
                int hr = op.PerformOperations();
                if (hr == COPYENGINE_E_USER_CANCELLED || op.GetAnyOperationsAborted()) sink.MarkAborted(hr);
            }
            finally { op.Unadvise(cookie); }
        }
        finally { Marshal.ReleaseComObject(op); }
    }

    /// <summary>Collects results and progress, and cancels from Pre* callbacks once the token is cancelled.</summary>
    /// <param name="topLevel">The items that were asked for: the shell also reports every nested child, but only
    /// these count as "done" (undo/redo and re-selection act on them).</param>
    private sealed class Sink(int totalItems, IProgress<OpProgress>? progress, CancellationToken ct, IEnumerable<string>? topLevel) : IFileOperationProgressSink
    {
        private readonly HashSet<string>? asked = topLevel is null ? null
            : new HashSet<string>(topLevel.Select(p => p.TrimEnd('\\')), StringComparer.OrdinalIgnoreCase);
        private readonly List<OpFailure> failures = [];
        private readonly List<(string, string)> done = [];
        private int doneItems;
        private long workDone, workTotal;
        private string? current;
        public bool Cancelled { get; private set; }

        public void Fail(string path, string message) => failures.Add(new OpFailure(path, message));
        public void MarkAborted(int hr) { if (ct.IsCancellationRequested || hr == COPYENGINE_E_USER_CANCELLED) Cancelled = true; }
        public OpResult Result() => new(Cancelled, failures, done);

        private int Pre(IShellItem item)
        {
            if (ct.IsCancellationRequested) { Cancelled = true; return COPYENGINE_E_USER_CANCELLED; }
            current = Path.GetFileName(PathOf(item));
            Report(); // also the sign of life the app's stall watch needs
            return 0;
        }

        private int Post(IShellItem item, int hr, IShellItem? created, string? fallbackTo = null)
        {
            string from = PathOf(item) ?? "";
            bool isAsked = asked is null || asked.Contains(from.TrimEnd('\\'));
            if (hr < 0)
            {
                if (hr != COPYENGINE_E_USER_CANCELLED) failures.Add(new OpFailure(from, ShellErrors.Describe(hr), ShellErrors.IsInUse(hr)));
            }
            else if (isAsked && (PathOf(created) ?? fallbackTo) is { } to)
            {
                done.Add((from, to));
            }
            if (isAsked) doneItems = Math.Min(totalItems, doneItems + 1);
            Report();
            return 0;
        }

        private void Report() => progress?.Report(new OpProgress(workDone, workTotal, doneItems, totalItems, current));

        public int StartOperations() => 0;
        public int FinishOperations(int hrResult) => 0;
        public int PreRenameItem(uint f, IShellItem i, string? n) => Pre(i);
        public int PostRenameItem(uint f, IShellItem i, string? n, int hr, IShellItem? c) => Post(i, hr, c);
        public int PreMoveItem(uint f, IShellItem i, IShellItem d, string? n) => Pre(i);
        public int PostMoveItem(uint f, IShellItem i, IShellItem d, string? n, int hr, IShellItem? c) => Post(i, hr, c);
        public int PreCopyItem(uint f, IShellItem i, IShellItem d, string? n) => Pre(i);
        public int PostCopyItem(uint f, IShellItem i, IShellItem d, string? n, int hr, IShellItem? c) => Post(i, hr, c);
        public int PreDeleteItem(uint f, IShellItem i) => Pre(i);
        public int PostDeleteItem(uint f, IShellItem i, int hr, IShellItem? c) => Post(i, hr, null, fallbackTo: PathOf(i));
        public int PreNewItem(uint f, IShellItem d, string? n) => ct.IsCancellationRequested ? COPYENGINE_E_USER_CANCELLED : 0;
        public int PostNewItem(uint f, IShellItem d, string? n, string? t, uint a, int hr, IShellItem? c)
        {
            string folder = PathOf(d) ?? "";
            if (hr < 0) failures.Add(new OpFailure(Path.Combine(folder, n ?? ""), ShellErrors.Describe(hr)));
            else done.Add((folder, PathOf(c) ?? Path.Combine(folder, n ?? "")));
            doneItems = 1;
            Report();
            return 0;
        }
        public int UpdateProgress(uint total, uint soFar)
        {
            workTotal = total;
            workDone = soFar;
            Report();
            return 0;
        }
        public int ResetTimer() => 0;
        public int PauseTimer() => 0;
        public int ResumeTimer() => 0;
    }
}
