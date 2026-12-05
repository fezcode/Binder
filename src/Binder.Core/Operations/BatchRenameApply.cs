namespace Binder.Core.Operations;

/// <param name="Renamed">(old path, new path) for every item that took its new name.</param>
/// <param name="Undo">One undo step for the batch (null when nothing changed).</param>
public sealed record BatchRenameResult(IReadOnlyList<(string From, string To)> Renamed, IReadOnlyList<OpFailure> Failures, UndoEntry? Undo);

public static partial class BatchRename
{
    /// <summary>
    /// Renames every planned item that changes and has no problem, through the shell. Undo (and redo) of the batch
    /// is an <see cref="UndoEntry.Renames"/>, which runs the same two-pass rename back.
    /// </summary>
    public static async Task<BatchRenameResult> ApplyAsync(IReadOnlyList<RenamePlanItem> plan)
    {
        var work = plan.Where(p => p.Problem is null && p.NewName != p.OldName).Select(p => (p.Path, p.NewName)).ToList();
        var (done, failures) = await RenamePairsAsync(work);
        UndoEntry? undo = done.Count > 0 ? new UndoEntry.Renames(done) : null;
        return new BatchRenameResult(done, failures, undo);
    }

    /// <summary>
    /// Renames each item in two passes: first all to temporary names, then each to its new name, so swaps and
    /// chains (a→b while b→c) never collide. Every item ends at its new name or, if that fails, back at its old one;
    /// only if even that fails is it left at the temporary name, and the failure says where it is.
    /// </summary>
    internal static async Task<(List<(string From, string To)> Done, List<OpFailure> Failures)> RenamePairsAsync(IReadOnlyList<(string Path, string NewName)> items)
    {
        var failures = new List<OpFailure>();
        var parked = new List<(string Original, string Temp, string NewName)>();
        string tag = Guid.NewGuid().ToString("N")[..8];

        for (int i = 0; i < items.Count; i++)
        {
            var (path, newName) = items[i];
            var r = await ShellFileOperation.RenameAsync(path, $"~binder-{tag}-{i}");
            if (r.Done.Count == 0) { failures.AddRange(r.Failures.DefaultIfEmpty(new OpFailure(path, "It couldn't be renamed."))); continue; }
            parked.Add((path, r.Done[0].To, newName));
        }

        var done = new List<(string, string)>();
        foreach (var (original, temp, newName) in parked)
        {
            var r = await ShellFileOperation.RenameAsync(temp, newName);
            if (r.Done.Count > 0) { done.Add((original, r.Done[0].To)); continue; }
            string reason = r.Failures.FirstOrDefault()?.Message ?? "It couldn't be renamed.";
            var back = await ShellFileOperation.RenameAsync(temp, Path.GetFileName(original.TrimEnd('\\')));
            failures.Add(back.Done.Count > 0
                ? new OpFailure(original, reason)
                : new OpFailure(original, $"{reason} It is now named “{Path.GetFileName(temp)}”."));
        }
        return (done, failures);
    }
}
