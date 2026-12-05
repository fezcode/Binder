namespace Binder.Core.Operations;

/// <summary>One of Binder's own operations, with enough detail to undo and redo it.</summary>
public abstract record UndoEntry(string Description)
{
    public sealed record Copied(IReadOnlyList<(string From, string To)> Pairs) : UndoEntry("Copy");
    public sealed record Moved(IReadOnlyList<(string From, string To)> Pairs) : UndoEntry("Move");
    public sealed record Renamed(string OldPath, string NewPath) : UndoEntry("Rename");
    public sealed record Created(string Path, bool Folder) : UndoEntry(Folder ? "New Folder" : "New File");
    public sealed record Recycled(IReadOnlyList<string> OriginalPaths, DateTime AtUtc) : UndoEntry("Move to Recycle Bin");
    /// <summary>Several steps undone as one, last step first (redone first step first).</summary>
    public sealed record Steps(string Label, IReadOnlyList<UndoEntry> Parts) : UndoEntry(Label);
    /// <summary>Rename N Items: undone and redone with the same two-pass rename, item by item.</summary>
    public sealed record Renames(IReadOnlyList<(string From, string To)> Pairs) : UndoEntry(Pairs.Count == 1 ? "Rename" : $"Rename {Pairs.Count} Items");
    /// <summary>
    /// A file or folder made from other items (an archive, a PDF, an extracted folder). Undo bins it; it can't be
    /// redone, since re-making it would need the whole operation again (an empty stand-in would be wrong).
    /// </summary>
    public sealed record Made(string Path, string Label) : UndoEntry(Label);
    /// <summary>Pictures turned 90°: undo turns them back.</summary>
    public sealed record Rotated(IReadOnlyList<string> Paths, bool Clockwise) : UndoEntry("Rotate");
}

/// <param name="NotUndone">Items left as they were because undoing them would have overwritten something.</param>
public sealed record UndoOutcome(string Description, IReadOnlyList<string> NotUndone);

/// <summary>
/// Undo/redo for Binder's own operations. Undo never overwrites: if the place an item would return to is
/// taken, that item is left alone and reported.
/// </summary>
public sealed class UndoHistory
{
    private readonly Stack<UndoEntry> undo = new(), redo = new();

    public bool CanUndo => undo.Count > 0;
    public bool CanRedo => redo.Count > 0;
    public string? UndoLabel => undo.TryPeek(out var e) ? "Undo " + e.Description : null;
    public string? RedoLabel => redo.TryPeek(out var e) ? "Redo " + e.Description : null;

    public void Record(UndoEntry entry)
    {
        undo.Push(entry);
        redo.Clear();
    }

    public async Task<UndoOutcome> UndoAsync()
    {
        if (!undo.TryPop(out var entry)) return new UndoOutcome("", []);
        var left = await ReverseAsync(entry);
        // Only what was actually undone can be redone: replaying the rest would act on whatever now sits there.
        if (entry is not UndoEntry.Made && Reduce(entry, left, undoing: true) is { } undone) redo.Push(undone);
        // A batch rename partly undone stays undoable for the items that didn't go back.
        if (entry is UndoEntry.Renames rn && left.Count > 0 && Keep(rn, left, undoing: true) is { } rest) undo.Push(rest);
        return new UndoOutcome("Undo " + entry.Description, left);
    }

    public async Task<UndoOutcome> RedoAsync()
    {
        if (!redo.TryPop(out var entry)) return new UndoOutcome("", []);
        var left = await ReapplyAsync(entry);
        if (Reduce(entry, left, undoing: false) is { } redone) undo.Push(redone);
        return new UndoOutcome("Redo " + entry.Description, left);
    }

    /// <summary>The entry minus the items listed in <paramref name="left"/>; null if nothing was done.</summary>
    private static UndoEntry? Reduce(UndoEntry entry, IReadOnlyList<string> left, bool undoing)
    {
        if (left.Count == 0) return entry;
        var skip = new HashSet<string>(left.Select(p => p.TrimEnd('\\')), StringComparer.OrdinalIgnoreCase);
        bool Kept(string p) => !skip.Contains(p.TrimEnd('\\'));
        UndoEntry? reduced = entry switch
        {
            // Undo works on each pair's current location (To); redo on its original (From).
            UndoEntry.Copied c => c.Pairs.Where(p => Kept(undoing ? p.To : p.From)).ToList() is { Count: > 0 } k ? new UndoEntry.Copied(k) : null,
            UndoEntry.Moved m => m.Pairs.Where(p => Kept(undoing ? p.To : p.From)).ToList() is { Count: > 0 } k ? new UndoEntry.Moved(k) : null,
            UndoEntry.Recycled r => r.OriginalPaths.Where(Kept).ToList() is { Count: > 0 } k ? r with { OriginalPaths = k } : null,
            UndoEntry.Renames rn => rn.Pairs.Where(p => Kept(undoing ? p.To : p.From)).ToList() is { Count: > 0 } k ? new UndoEntry.Renames(k) : null,
            UndoEntry.Rotated ro => ro.Paths.Where(Kept).ToList() is { Count: > 0 } k ? ro with { Paths = k } : null,
            // A grouped step only partly undone can't be redone safely as a whole.
            _ => null, // single-item entries (rename, new item): it either happened or it didn't
        };
        return reduced;
    }

    /// <summary>The pairs of a batch rename that were left as they were (still to undo).</summary>
    private static UndoEntry.Renames? Keep(UndoEntry.Renames entry, IReadOnlyList<string> left, bool undoing)
    {
        var stuck = new HashSet<string>(left.Select(p => p.TrimEnd('\\')), StringComparer.OrdinalIgnoreCase);
        var k = entry.Pairs.Where(p => stuck.Contains((undoing ? p.To : p.From).TrimEnd('\\'))).ToList();
        return k.Count > 0 ? new UndoEntry.Renames(k) : null;
    }

    /// <summary>Renames current→target pairs in two passes; returns the current paths left as they were.</summary>
    private static async Task<IReadOnlyList<string>> RenameBackAsync(IEnumerable<(string Current, string Target)> pairs)
    {
        var left = new List<string>();
        var work = new List<(string, string)>();
        var all = pairs.ToList();
        // A target held by another item of the same batch frees up as that item moves (swaps, chains).
        var moving = new HashSet<string>(all.Select(p => p.Current.TrimEnd('\\')), StringComparer.OrdinalIgnoreCase);
        foreach (var (current, target) in all)
        {
            bool caseOnly = string.Equals(current, target, StringComparison.OrdinalIgnoreCase);
            // Never over something else that now has the old name (undo never overwrites).
            if (!Path.Exists(current) || (!caseOnly && Path.Exists(target) && !moving.Contains(target.TrimEnd('\\')))) left.Add(current);
            else work.Add((current, Path.GetFileName(target.TrimEnd('\\'))));
        }
        var (done, _) = await BatchRename.RenamePairsAsync(work);
        var moved = new HashSet<string>(done.Select(d => d.From), StringComparer.OrdinalIgnoreCase);
        left.AddRange(work.Select(w => w.Item1).Where(p => !moved.Contains(p)));
        return left;
    }

    private static async Task<IReadOnlyList<string>> RotateAsync(IEnumerable<string> paths, bool clockwise)
    {
        var left = new List<string>();
        await Task.Run(() =>
        {
            foreach (var p in paths)
            {
                try { Polish.ImageTools.Rotate(p, clockwise); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException) { left.Add(p); }
            }
        });
        return left;
    }

    private static async Task<IReadOnlyList<string>> ReverseAsync(UndoEntry entry)
    {
        switch (entry)
        {
            case UndoEntry.Renames rn:
                return await RenameBackAsync(rn.Pairs.Select(p => (p.To, p.From)));
            case UndoEntry.Made made:
                return await RecycleAsync([made.Path]);
            case UndoEntry.Rotated ro:
                return await RotateAsync(ro.Paths, !ro.Clockwise);
            case UndoEntry.Copied c:
                return await RecycleAsync(c.Pairs.Select(p => p.To));
            case UndoEntry.Moved m:
                return await MoveAsync(m.Pairs.Select(p => (Current: p.To, Target: p.From)));
            case UndoEntry.Renamed r:
                return await RenameAsync(r.NewPath, r.OldPath);
            case UndoEntry.Created cr:
                return await RecycleAsync([cr.Path]);
            case UndoEntry.Recycled rc:
                var left = new List<string>();
                foreach (var p in rc.OriginalPaths)
                    if (await RecycleBin.RestoreAsync(p, rc.AtUtc) is null) left.Add(p);
                return left;
            case UndoEntry.Steps s:
                // Last step first; stop at the first step that couldn't be fully undone, so an earlier step
                // (e.g. removing a new folder) never runs while a later one left items behind in it.
                foreach (var part in s.Parts.Reverse())
                {
                    if (part is UndoEntry.Created { Folder: true } folder && Directory.Exists(folder.Path)
                        && Directory.EnumerateFileSystemEntries(folder.Path).Any())
                        return [folder.Path]; // something is still inside: keep the folder
                    var partLeft = await ReverseAsync(part);
                    if (partLeft.Count > 0) return partLeft;
                }
                return [];
            default:
                return [];
        }
    }

    private static async Task<IReadOnlyList<string>> ReapplyAsync(UndoEntry entry)
    {
        switch (entry)
        {
            case UndoEntry.Copied c:
                var left = new List<string>();
                var ops = new List<PlannedOp>();
                foreach (var (from, to) in c.Pairs)
                {
                    if (Path.Exists(to) || !Path.Exists(from)) left.Add(from);
                    else ops.Add(new PlannedOp(TransferKind.Copy, from, Path.GetDirectoryName(to)!, Path.GetFileName(to), false));
                }
                var result = await ShellFileOperation.TransferAsync(new TransferPlan(ops, null, []), null, default);
                left.AddRange(result.Failures.Select(f => f.Path));
                return left;
            case UndoEntry.Moved m:
                return await MoveAsync(m.Pairs.Select(p => (Current: p.From, Target: p.To)));
            case UndoEntry.Renamed r:
                return await RenameAsync(r.OldPath, r.NewPath);
            case UndoEntry.Created cr:
                if (Path.Exists(cr.Path)) return [cr.Path];
                var made = await ShellFileOperation.NewItemAsync(Path.GetDirectoryName(cr.Path)!, Path.GetFileName(cr.Path), cr.Folder);
                return made.Failures.Select(f => f.Path).ToList();
            case UndoEntry.Recycled rc:
                return await RecycleAsync(rc.OriginalPaths);
            case UndoEntry.Renames rn:
                return await RenameBackAsync(rn.Pairs.Select(p => (p.From, p.To)));
            case UndoEntry.Rotated ro:
                return await RotateAsync(ro.Paths, ro.Clockwise);
            case UndoEntry.Steps s:
                foreach (var part in s.Parts)
                {
                    var partLeft = await ReapplyAsync(part);
                    if (partLeft.Count > 0) return partLeft;
                }
                return [];
            default:
                return [];
        }
    }

    private static async Task<IReadOnlyList<string>> RecycleAsync(IEnumerable<string> paths)
    {
        var existing = paths.Where(Path.Exists).ToList();
        if (existing.Count == 0) return [];
        var r = await ShellFileOperation.DeleteAsync(existing, permanent: false, null, default);
        return r.Failures.Select(f => f.Path).ToList();
    }

    private static async Task<IReadOnlyList<string>> MoveAsync(IEnumerable<(string Current, string Target)> pairs)
    {
        var left = new List<string>();
        var ops = new List<PlannedOp>();
        foreach (var (current, target) in pairs)
        {
            if (!Path.Exists(current) || Path.Exists(target)) { left.Add(current); continue; }
            ops.Add(new PlannedOp(TransferKind.Move, current, Path.GetDirectoryName(target)!, Path.GetFileName(target), false));
        }
        var r = await ShellFileOperation.TransferAsync(new TransferPlan(ops, null, []), null, default);
        left.AddRange(r.Failures.Select(f => f.Path));
        return left;
    }

    private static async Task<IReadOnlyList<string>> RenameAsync(string current, string target)
    {
        bool caseOnly = string.Equals(current, target, StringComparison.OrdinalIgnoreCase);
        if (!Path.Exists(current) || (!caseOnly && Path.Exists(target))) return [current];
        var r = await ShellFileOperation.RenameAsync(current, Path.GetFileName(target));
        return r.Failures.Select(f => f.Path).ToList();
    }
}
