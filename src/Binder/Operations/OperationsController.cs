using Binder.Core.Operations;
using Binder.Core.Places;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;

namespace Binder.Operations;

/// <summary>What the controller needs from the window.</summary>
internal interface IOperationsHost
{
    XamlRoot XamlRoot { get; }
    DispatcherQueue Dispatcher { get; }
    void ShowBanner(string text);
    /// <summary>Null text hides the panel.</summary>
    void ShowProgress(string? text, double fraction);
    /// <summary>Refresh the list and select these paths (the results of an operation).</summary>
    Task RefreshAndSelectAsync(IReadOnlyList<string> paths);
    /// <summary>An operation started (shown in the toolbar's Operations list).</summary>
    /// <param name="subject">What it works on ("“name”", "3 items"), when known.</param>
    /// <param name="route">Where from and to ("from “Downloads” to “Series”"), when it moves things.</param>
    void OperationBegan(string verb, string? subject, string? route);
    /// <summary>Every report Windows sends while it runs (for the details: speed, time left, items left).</summary>
    void OperationProgress(OpProgress progress, double fraction);
    /// <summary>The size of what the running operation works on, measured in the background.</summary>
    void OperationMeasured(Measurement measurement);
    /// <summary>The running operation ended; <paramref name="problem"/> is the first failure, if any.</summary>
    void OperationEnded(bool cancelled, string? problem);
    /// <summary>An operation changed these folders: other windows showing them refresh too.</summary>
    void FoldersChanged(IReadOnlyCollection<string> folders);
}

/// <summary>
/// Runs Binder's file operations for one window: plans (asking about clashes), executes through the shell,
/// shows progress after 400 ms, reports failures, records undo, then refreshes and selects the results.
/// One operation at a time; later requests wait their turn.
/// </summary>
internal sealed class OperationsController(IOperationsHost host) : IClashResolver
{
    private readonly SemaphoreSlim oneAtATime = new(1, 1);
    private readonly UndoHistory history = new();
    private CancellationTokenSource? running;

    public bool CanUndo => history.CanUndo;
    public bool CanRedo => history.CanRedo;
    public string? UndoLabel => history.UndoLabel;
    public string? RedoLabel => history.RedoLabel;

    /// <summary>Cancelling takes effect when Windows next asks (before the next item), so say it is on its way.</summary>
    public void CancelRunning()
    {
        running?.Cancel();
        shownNow?.Cancelling();
    }

    /// <summary>True while a clash prompt is open (the progress panel stays hidden meanwhile).</summary>
    internal bool Prompting { get; private set; }

    public Task CopyOrMoveAsync(TransferKind kind, IReadOnlyList<string> sources, string destination) =>
        RunAsync(kind == TransferKind.Copy ? "Copying" : "Moving", watch: true, subject: OperationText.Subject(sources), measure: sources,
            route: $"from {Place(Parents(sources).FirstOrDefault())} to {Place(destination)}", touched: [destination, .. Parents(sources)], work: async (progress, ct) =>
        {
            var plan = await Task.Run(() => ConflictPlanner.PlanAsync(kind, sources, destination, this, ct), ct);
            if (plan.Refusal is not null) { Fail(kind == TransferKind.Copy ? "This can't be copied here" : "This can't be moved here", plan.Refusal); return []; }
            var result = await ShellFileOperation.TransferAsync(plan, progress, ct);
            Report(result, kind == TransferKind.Copy ? "copied" : "moved");
            if (result.Done.Count > 0)
                history.Record(kind == TransferKind.Copy ? new UndoEntry.Copied(result.Done) : new UndoEntry.Moved(result.Done));
            return result.Done.Select(d => d.To).ToList();
        });

    public Task DuplicateAsync(IReadOnlyList<string> paths)
    {
        // Copying into the items' own folder makes "name - Copy" items (the planner never asks).
        var byFolder = paths.GroupBy(p => Path.GetDirectoryName(p.TrimEnd('\\'))!, StringComparer.OrdinalIgnoreCase).ToList();
        return byFolder.Count == 1 ? CopyOrMoveAsync(TransferKind.Copy, paths, byFolder[0].Key) : Task.CompletedTask;
    }

    public async Task DeleteAsync(IReadOnlyList<string> paths, bool permanent)
    {
        if (paths.Count == 0) return;
        if (permanent && !await Dialogs.ConfirmPermanentDeleteAsync(host.XamlRoot, paths.Count, Path.GetFileName(paths[0].TrimEnd('\\'))))
            return;

        // Where there is no Recycle Bin (network shares, most USB drives) a delete is permanent: ask first.
        var recycle = permanent ? [] : paths.Where(RecycleBin.CanRecycle).ToList();
        var destroy = permanent ? paths.ToList() : [];
        var noBin = permanent ? [] : paths.Except(recycle).ToList();
        if (noBin.Count > 0 && await Dialogs.ConfirmPermanentDeleteAsync(host.XamlRoot, noBin.Count, Path.GetFileName(noBin[0].TrimEnd('\\')),
                "These can't be moved to the Recycle Bin, so deleting them is permanent."))
            destroy.AddRange(noBin);
        await RunDeleteAsync(recycle, destroy);
    }

    /// <summary>The delete itself, already confirmed. Try Again runs it once more for what is still there.</summary>
    private async Task RunDeleteAsync(IReadOnlyList<string> recycle, IReadOnlyList<string> destroy)
    {
        if (recycle.Count == 0 && destroy.Count == 0) return;
        Task Again() => RunDeleteAsync(recycle.Where(Path.Exists).ToList(), destroy.Where(Path.Exists).ToList());
        await RunAsync(recycle.Count == 0 ? "Deleting" : "Moving to Recycle Bin", watch: true, subject: OperationText.Subject([.. recycle, .. destroy]), measure: [.. recycle, .. destroy],
            route: $"in {Place(Parents([.. recycle, .. destroy]).FirstOrDefault())}", touched: [Location.RecycleBin, .. Parents(recycle), .. Parents(destroy)], work: async (progress, ct) =>
        {
            var at = DateTime.UtcNow.AddSeconds(-1);
            if (recycle.Count > 0)
            {
                var recycled = await ShellFileOperation.DeleteAsync(recycle, permanent: false, progress, ct);
                Report(recycled, "moved to the Recycle Bin", Again);
                var gone = recycle.Where(p => !Path.Exists(p)).ToList();
                if (gone.Count > 0) history.Record(new UndoEntry.Recycled(gone, at)); // only what really went to the bin
            }
            if (destroy.Count > 0) Report(await ShellFileOperation.DeleteAsync(destroy, permanent: true, progress, ct), "deleted", Again);
            return [];
        });
    }

    /// <summary>Puts recycled items back where they came from (never over something now in their place).</summary>
    public Task RestoreRecycledAsync(IReadOnlyList<string> dataPaths) =>
        RunAsync("Restoring", subject: dataPaths.Count == 1 ? "1 item" : $"{dataPaths.Count} items", work: async (_, _) =>
        {
            var restored = new List<string>();
            var blocked = new List<string>();
            foreach (var data in dataPaths)
            {
                if (RecycleBin.FindByData(data) is not { } item) continue;
                if (await RecycleBin.RestoreItemAsync(item) is { } back) restored.Add(back);
                else blocked.Add(Path.GetFileName(item.OriginalPath));
            }
            if (blocked.Count > 0)
                Fail(blocked.Count == 1 ? $"“{blocked[0]}” couldn't be restored" : $"{blocked.Count} items couldn't be restored",
                    blocked.Count == 1 ? "Something with that name is in its original place."
                        : $"Something with the same name is in their original places: {string.Join(", ", blocked.Take(3).Select(n => $"“{n}”"))}{(blocked.Count > 3 ? "…" : "")}.");
            return [];
        });

    /// <summary>Permanently deletes recycled items (their content and their bin record), after confirmation.</summary>
    public async Task DeleteRecycledAsync(IReadOnlyList<string> dataPaths)
    {
        var items = dataPaths.Select(RecycleBin.FindByData).OfType<RecycledItem>().ToList();
        if (items.Count == 0) return;
        if (!await Dialogs.ConfirmPermanentDeleteAsync(host.XamlRoot, items.Count, Path.GetFileName(items[0].OriginalPath))) return;
        await RunAsync("Deleting", watch: true, subject: OperationText.Subject([.. items.Select(i => i.OriginalPath)]), work: async (progress, ct) =>
        {
            Report(await ShellFileOperation.DeleteAsync(items.SelectMany(i => new[] { i.DataPath, i.InfoFile }).ToList(), permanent: true, progress, ct), "deleted");
            return [];
        });
    }

    public Task ExtractAllAsync(string zipFile) =>
        RunAsync("Extracting", subject: OperationText.Subject([zipFile]), work: async (_, ct) =>
        {
            try
            {
                string folder = await Binder.Core.Places.ZipReader.ExtractAllAsync(zipFile, ct);
                history.Record(new UndoEntry.Made(folder, "Extract"));
                return [folder];
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                Fail("The archive couldn't be extracted", e.Message);
                return [];
            }
        });

    /// <returns>The new path, or null if the name was rejected or the rename failed.</returns>
    public async Task<string?> RenameAsync(string path, string newName)
    {
        string folder = Path.GetDirectoryName(path.TrimEnd('\\'))!;
        string current = Path.GetFileName(path.TrimEnd('\\'));
        if (newName == current) return path;
        if (Names.Validate(newName, folder, current) is { } reason) { host.ShowBanner(reason); return null; }
        string? renamed = null;
        await RunAsync("Renaming", subject: OperationText.Subject([path]), work: async (_, _) =>
        {
            var result = await ShellFileOperation.RenameAsync(path, newName);
            Report(result, "renamed", () => RenameAsync(path, newName));
            if (result.Done.Count == 0) return [];
            renamed = result.Done[0].To;
            history.Record(new UndoEntry.Renamed(path, renamed));
            return [renamed];
        });
        return renamed;
    }

    /// <returns>The new item's path (the app starts inline rename on it).</returns>
    public async Task<string?> NewItemAsync(string folder, bool folderItem)
    {
        string name = folderItem
            ? Names.NewItemName("New folder", "", n => Path.Exists(Path.Combine(folder, n)))
            : Names.NewItemName("New Text Document", ".txt", n => Path.Exists(Path.Combine(folder, n)));
        string? created = null;
        await RunAsync(folderItem ? "Creating folder" : "Creating file", async (_, _) =>
        {
            var result = await ShellFileOperation.NewItemAsync(folder, name, folderItem);
            Report(result, "created");
            if (result.Done.Count == 0) return [];
            created = result.Done[0].To;
            history.Record(new UndoEntry.Created(created, folderItem));
            return [created];
        });
        return created;
    }

    /// <summary>New Folder with Selection: a new folder beside the items, holding them. Returns the folder (to rename).</summary>
    public async Task<string?> NewFolderWithItemsAsync(IReadOnlyList<string> items)
    {
        string parent = Path.GetDirectoryName(items[0].TrimEnd('\\'))!;
        string? folder = null;
        await RunAsync("Moving", watch: true, subject: OperationText.Subject(items), work: async (progress, ct) =>
        {
            var made = await Folders.WithItemsAsync(parent, items, progress, ct);
            if (made.Folder is null) { Report(made.Moved, "created"); return []; }
            Report(made.Moved, "moved");
            folder = made.Folder;
            history.Record(made.Undo!);
            return [folder];
        });
        return folder;
    }

    public Task CompressAsync(IReadOnlyList<string> paths) =>
        RunAsync("Compressing", subject: OperationText.Subject(paths), work: async (progress, ct) =>
        {
            string folder = Path.GetDirectoryName(paths[0].TrimEnd('\\'))!;
            try
            {
                string zip = await ZipMaker.CreateAsync(paths, folder, progress, ct);
                history.Record(new UndoEntry.Made(zip, "Compress"));
                return [zip];
            }
            catch (OperationCanceledException) { return []; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                Fail("The archive couldn't be made", e.Message);
                return [];
            }
        });

    /// <summary>Rename N Items: applies a checked plan as one undoable step.</summary>
    public Task BatchRenameAsync(IReadOnlyList<RenamePlanItem> plan) =>
        RunAsync("Renaming", subject: $"{plan.Count} items", work: async (_, _) =>
        {
            var result = await BatchRename.ApplyAsync(plan);
            Report(new OpResult(false, result.Failures, result.Renamed), "renamed");
            if (result.Undo is not null) history.Record(result.Undo);
            return result.Renamed.Select(r => r.To).ToList();
        });

    /// <summary>Extract All for any archive (ZIP, 7z, RAR, tar…) into a new folder beside it.</summary>
    public Task ExtractArchiveAsync(string archive) =>
        RunAsync("Extracting", subject: OperationText.Subject([archive]), work: async (_, ct) =>
        {
            try
            {
                string folder = await Binder.Core.Places.Archives.ExtractAsync(archive, ct);
                history.Record(new UndoEntry.Made(folder, "Extract"));
                return [folder];
            }
            catch (OperationCanceledException) { return []; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or NotSupportedException)
            {
                Fail("The archive couldn't be extracted", e.Message);
                return [];
            }
        });

    /// <summary>Compress to 7z or tar.gz: a new archive beside the items, named after the first one or "Archive".</summary>
    public Task CompressAsAsync(IReadOnlyList<string> paths, Binder.Core.Places.ArchiveFormat format) =>
        RunAsync("Compressing", subject: OperationText.Subject(paths), work: async (_, ct) =>
        {
            string folder = Path.GetDirectoryName(paths[0].TrimEnd('\\'))!;
            string ext = format == Binder.Core.Places.ArchiveFormat.SevenZip ? ".7z" : ".tar.gz";
            string stem = paths.Count == 1 ? Path.GetFileNameWithoutExtension(paths[0].TrimEnd('\\')) : "Archive";
            string name = Names.NewItemName(stem, ext, n => Path.Exists(Path.Combine(folder, n)));
            string destination = Path.Combine(folder, name);
            try
            {
                await Binder.Core.Places.Archives.CreateAsync(paths, destination, format, ct);
                history.Record(new UndoEntry.Made(destination, "Compress"));
                return [destination];
            }
            catch (OperationCanceledException) { return []; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                Fail("The archive couldn't be made", e.Message);
                return [];
            }
        });

    /// <summary>Quick Actions › Rotate: each picture turned 90° in place.</summary>
    public Task RotateAsync(IReadOnlyList<string> images, bool clockwise) =>
        RunAsync("Rotating", subject: OperationText.Subject(images), work: async (_, ct) =>
        {
            var failed = new List<OpFailure>();
            var turned = new List<string>();
            try
            {
                await Task.Run(() =>
                {
                    foreach (var image in images)
                    {
                        ct.ThrowIfCancellationRequested();
                        try { Binder.Core.Polish.ImageTools.Rotate(image, clockwise); turned.Add(image); }
                        catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException) { failed.Add(new OpFailure(image, e.Message)); }
                    }
                }, ct);
            }
            finally
            {
                // Recorded even when cancelled part-way: undo turns back exactly the pictures that were turned.
                if (turned.Count > 0) history.Record(new UndoEntry.Rotated(turned, clockwise));
            }
            Report(new OpResult(false, failed, []), "rotated");
            return images.ToList();
        });

    /// <summary>Quick Actions › Create PDF: one page per picture, in the order given.</summary>
    public Task MakePdfAsync(IReadOnlyList<string> images) =>
        RunAsync("Creating PDF", subject: images.Count == 1 ? OperationText.Subject(images) : $"from {images.Count} pictures", work: async (_, _) =>
        {
            string folder = Path.GetDirectoryName(images[0])!;
            string stem = images.Count == 1 ? Path.GetFileNameWithoutExtension(images[0]) : "Images";
            string pdf = Path.Combine(folder, Names.NewItemName(stem, ".pdf", n => Path.Exists(Path.Combine(folder, n))));
            try
            {
                await Task.Run(() => Binder.Core.Polish.PdfMaker.FromImages(images, pdf));
                history.Record(new UndoEntry.Made(pdf, "Create PDF"));
                return [pdf];
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                Fail("The PDF couldn't be created", e.Message);
                return [];
            }
        });

    public Task UndoAsync() => UndoRedoAsync(undo: true);
    public Task RedoAsync() => UndoRedoAsync(undo: false);

    private Task UndoRedoAsync(bool undo) =>
        RunAsync(undo ? "Undoing" : "Redoing", async (_, _) =>
        {
            if (undo ? !history.CanUndo : !history.CanRedo) return [];
            var outcome = undo ? await history.UndoAsync() : await history.RedoAsync();
            if (outcome.NotUndone.Count > 0)
                host.ShowBanner($"{outcome.Description}: {outcome.NotUndone.Count} item(s) were left as they are because something else is in their place now.");
            return [];
        });

    /// <summary>Test instances only (BINDER_TEST_DIALOG=stallrun): a watched operation that reports nothing.</summary>
    internal Task RunSilentForTestAsync(TimeSpan time) =>
        RunAsync("Deleting", watch: true, work: async (_, ct) => { await Task.Delay(time, ct); return []; });

    // ---- plumbing ----------------------------------------------------------------------------------

    private static IEnumerable<string> Parents(IEnumerable<string> paths) =>
        paths.Select(p => Path.GetDirectoryName(p.TrimEnd('\\'))).OfType<string>();

    /// <summary>A folder as a person names it: “Series”, or “D:\” for a drive.</summary>
    private static string Place(string? folder) =>
        folder is null ? "?" : Path.GetFileName(folder.TrimEnd('\\')) is { Length: > 0 } name ? $"“{name}”" : $"“{folder}”";

    /// <param name="watch">A shell operation: Windows reports as it goes, so silence means it is stuck or asking
    /// something (archives, PDFs and the like report nothing and are not watched).</param>
    private async Task RunAsync(string verb, Func<IProgress<OpProgress>, CancellationToken, Task<IReadOnlyList<string>>> work, IEnumerable<string>? touched = null, bool watch = false, string? subject = null,
        IReadOnlyList<string>? measure = null, string? route = null)
    {
        if (!oneAtATime.Wait(0))
        {
            // Never wait in silence behind another operation.
            host.ShowBanner($"{verb} will start when the current operation finishes.");
            await oneAtATime.WaitAsync();
        }
        touchedNow = touched?.ToList() ?? [];
        lastProblem = null;
        problems.Clear();
        bool cancelled = false;
        host.OperationBegan(verb, subject, route);
        using var cts = running = new CancellationTokenSource();
        if (measure is { Count: > 0 })
        {
            // The size behind speed and "4.3 GB left": measured beside the operation, never holding it up.
            var token = cts.Token;
            _ = Task.Run(() => OperationStats.Measure(measure, token), token).ContinueWith(t =>
            {
                if (t.IsCompletedSuccessfully) host.Dispatcher.TryEnqueue(() => { if (!token.IsCancellationRequested && running == cts) host.OperationMeasured(t.Result); });
            }, TaskScheduler.Default);
        }
        var shown = shownNow = new DispatcherQueueTimerHolder(host, verb, () => Prompting, watch, cts);
        var progress = new Progress<OpProgress>(p => shown.Update(p)); // reports arrive on the UI thread
        List<Problem> toShow = [];
        try
        {
            var results = await work(progress, cts.Token);
            await host.RefreshAndSelectAsync(results);
            host.FoldersChanged(Changed(results));
        }
        catch (OperationCanceledException)
        {
            cancelled = true;
            await host.RefreshAndSelectAsync([]);
            host.FoldersChanged(Changed([])); // a cancelled copy can still have done part of the work
        }
        finally
        {
            host.OperationEnded(cancelled, lastProblem);
            shown.Stop();
            shownNow = null;
            running = null;
            toShow = [.. problems];
            problems.Clear();
            oneAtATime.Release();
        }
        if (toShow.Count > 0) _ = ShowProblemsAsync(toShow);
    }

    /// <summary>Something an operation couldn't do: shown in a modal once the operation has ended.</summary>
    private sealed record Problem(string? Title, string? Message, IReadOnlyList<OpFailure> Failures, string PastVerb, Func<Task>? Retry);

    private readonly List<Problem> problems = [];
    private DispatcherQueueTimerHolder? shownNow;

    private async Task ShowProblemsAsync(List<Problem> list)
    {
        try
        {
            foreach (var problem in list)
            {
                var report = problem.Title is not null
                    ? new ProblemReport(problem.Title, problem.Message ?? "", [], 0)
                    : await Task.Run(() => ProblemReport.Build(problem.Failures, problem.PastVerb, LockingPrograms.For)); // asks Windows who holds each file
                if (await Dialogs.ShowProblemAsync(host.XamlRoot, report, problem.Retry is not null) && problem.Retry is not null)
                    await problem.Retry();
            }
        }
        catch (Exception e) { App.Log("operation problem", e); }
    }

    /// <summary>The operation as a whole couldn't be done (a refusal, a broken archive…).</summary>
    private void Fail(string title, string message)
    {
        lastProblem = message;
        problems.Add(new Problem(title, message, [], "", null));
    }

    private HashSet<string> Changed(IReadOnlyList<string> results)
    {
        var folders = new HashSet<string>(Parents(results), StringComparer.OrdinalIgnoreCase);
        foreach (var f in touchedNow) folders.Add(f.TrimEnd('\\'));
        return folders;
    }

    private IEnumerable<string> touchedNow = [];
    private string? lastProblem;

    /// <summary>Items an operation couldn't handle: the user is told in a modal (what, why, which program holds it),
    /// with Try Again when <paramref name="retry"/> is given.</summary>
    private void Report(OpResult result, string pastVerb, Func<Task>? retry = null)
    {
        if (result.Failures.Count == 0) return;
        var first = result.Failures[0];
        string name = Path.GetFileName(first.Path) is { Length: > 0 } n ? n : first.Path;
        lastProblem = result.Failures.Count == 1 ? $"“{name}”: {first.Message}" : $"{result.Failures.Count} items failed. First: “{name}”: {first.Message}";
        problems.Add(new Problem(null, null, result.Failures, pastVerb, result.Cancelled ? null : retry));
    }

    async Task<(Resolution Choice, bool ApplyToAll)> IClashResolver.ResolveAsync(Clash clash, CancellationToken ct)
    {
        // The planner runs on a worker; the prompt must be shown on the UI thread.
        var answer = new TaskCompletionSource<(Resolution, bool)?>();
        host.Dispatcher.TryEnqueue(async () =>
        {
            Prompting = true;
            host.ShowProgress(null, 0); // nothing is copying while the user decides
            try { answer.SetResult(await Dialogs.AskClashAsync(host.XamlRoot, clash)); }
            catch (Exception e) { answer.SetException(e); }
            finally { Prompting = false; }
        });
        var result = await answer.Task.WaitAsync(ct);
        return result ?? throw new OperationCanceledException(); // Esc cancels the whole operation
    }

    /// <summary>
    /// Shows the progress panel only for operations that take longer than 400 ms, and watches a shell operation for
    /// silence: a Windows prompt waiting behind the window is brought forward, and after
    /// <see cref="StallSeconds"/> s without any sign of life the user is asked whether to keep waiting.
    /// </summary>
    private sealed class DispatcherQueueTimerHolder
    {
        private const int StallSeconds = 10;
        private readonly IOperationsHost host;
        private readonly string verb;
        private readonly Func<bool> prompting;
        private readonly CancellationTokenSource cts;
        private readonly DispatcherQueueTimer timer;
        private readonly DispatcherQueueTimer? pulse;
        private readonly StallWatch stall = new(TimeSpan.FromSeconds(StallSeconds), DateTime.UtcNow);
        private OpProgress? last;
        private bool visible, cancelling, windowsAsking, stopped;
        private nint raised;
        private Modal? warning;

        public DispatcherQueueTimerHolder(IOperationsHost host, string verb, Func<bool> prompting, bool watch, CancellationTokenSource cts)
        {
            this.host = host;
            this.verb = verb;
            this.prompting = prompting;
            this.cts = cts;
            timer = host.Dispatcher.CreateTimer();
            timer.Interval = TimeSpan.FromMilliseconds(400);
            timer.IsRepeating = false;
            timer.Tick += (_, _) => { visible = true; Render(); };
            timer.Start();
            if (!watch) return;
            pulse = host.Dispatcher.CreateTimer();
            pulse.Interval = TimeSpan.FromSeconds(1);
            pulse.Tick += (_, _) => Pulse();
            pulse.Start();
        }

        public void Update(OpProgress p)
        {
            last = p;
            if (!stopped) host.OperationProgress(p, Fraction(p));
            stall.Beat(DateTime.UtcNow);
            windowsAsking = false;
            warning?.Close(false); // it got going again
            if (visible) Render();
        }

        public void Cancelling()
        {
            cancelling = true;
            visible = true;
            Render();
        }

        private void Pulse()
        {
            if (stopped) return;
            var now = DateTime.UtcNow;
            if (prompting()) { stall.Beat(now); return; } // Binder's own question: waiting for the user is not a stall
            if (warning is not null) return;
            if (stall.Quiet(now) >= TimeSpan.FromSeconds(2) && ShellPrompts.Find() is var prompt and not 0)
            {
                // Windows is asking something (a clash mid-copy, too big for the bin…): make sure it can be seen.
                stall.Beat(now);
                if (prompt != raised) { raised = prompt; ShellPrompts.Raise(prompt); }
                if (!windowsAsking) { windowsAsking = true; visible = true; Render(); }
                return;
            }
            if (windowsAsking) { windowsAsking = false; Render(); }
            if (stall.ShouldWarn(now)) _ = WarnAsync();
        }

        private async Task WarnAsync()
        {
            try
            {
                visible = true;
                Render();
                var modal = warning = Dialogs.StallWarning(host.XamlRoot, verb, last?.CurrentName, StallSeconds);
                bool cancel = await modal.ShowAsync();
                warning = null;
                if (cancel && !stopped) { cts.Cancel(); Cancelling(); }
            }
            catch (Exception e) { warning = null; App.Log("stall warning", e); }
        }

        private void Render()
        {
            if (prompting() || stopped) return;
            var p = last;
            string text = cancelling ? $"Cancelling — waiting for Windows to stop{(p?.CurrentName is { Length: > 0 } n ? $" at {n}" : "")}…"
                : windowsAsking ? $"{verb}: Windows is asking a question. Answer it to continue."
                : p is null ? $"{verb}…"
                : p.TotalItems > 1 ? $"{verb} {Math.Min(p.DoneItems + 1, p.TotalItems)} of {p.TotalItems} — {p.CurrentName}"
                : $"{verb} {p.CurrentName}";
            host.ShowProgress(text, p is null ? 0 : Fraction(p));
        }

        private static double Fraction(OpProgress p) =>
            p.TotalWork > 0 ? (double)p.DoneWork / p.TotalWork
            : p.TotalItems > 0 ? (double)p.DoneItems / p.TotalItems : 0;

        public void Stop()
        {
            stopped = true;
            timer.Stop();
            pulse?.Stop();
            warning?.Close(false);
            host.ShowProgress(null, 0);
        }
    }
}
