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
        string tag = Guid.NewGuid().ToString("N")[..8];
        // Where each item is right now. Renaming a folder moves everything inside it, so the paths of items below
        // a renamed folder (still to do, parked, or done) are rewritten as it goes.
        var current = items.Select(i => i.Path).ToArray();
        var temps = new string?[items.Count];
        var finals = new string?[items.Count];
        void Moved(string from, string to)
        {
            string prefix = from.TrimEnd('\\') + "\\";
            string Rewrite(string p) => p.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ? to.TrimEnd('\\') + "\\" + p[prefix.Length..] : p;
            for (int k = 0; k < items.Count; k++)
            {
                current[k] = Rewrite(current[k]);
                if (temps[k] is { } tp) temps[k] = Rewrite(tp);
                if (finals[k] is { } fp) finals[k] = Rewrite(fp);
            }
        }
        // Journal first, so a crash between the passes can be put right at the next start.
        string journal = RenameJournal.NewFile();
        RenameJournal.Write(journal, items.Select((it, i) => (it.Path, Path.Combine(Path.GetDirectoryName(it.Path.TrimEnd('\\'))!, $"~binder-{tag}-{i}"), it.NewName)).ToList());
        try
        {
            for (int i = 0; i < items.Count; i++)
            {
                var r = await ShellFileOperation.RenameAsync(current[i], $"~binder-{tag}-{i}");
                if (r.Done.Count == 0) { failures.AddRange(r.Failures.DefaultIfEmpty(new OpFailure(items[i].Path, "It couldn't be renamed."))); continue; }
                Moved(current[i], r.Done[0].To);
                temps[i] = r.Done[0].To;
            }

            for (int i = 0; i < items.Count; i++)
            {
                if (temps[i] is not { } temp) continue;
                var r = await ShellFileOperation.RenameAsync(temp, items[i].NewName);
                if (r.Done.Count > 0)
                {
                    Moved(temp, r.Done[0].To);
                    finals[i] = r.Done[0].To;
                    continue;
                }
                string reason = r.Failures.FirstOrDefault()?.Message ?? "It couldn't be renamed.";
                var back = await ShellFileOperation.RenameAsync(temp, Path.GetFileName(items[i].Path.TrimEnd('\\')));
                if (back.Done.Count > 0) Moved(temp, back.Done[0].To);
                failures.Add(back.Done.Count > 0
                    ? new OpFailure(items[i].Path, reason)
                    : new OpFailure(items[i].Path, $"{reason} It is now named “{Path.GetFileName(temp)}”."));
            }
        }
        finally { RenameJournal.Delete(journal); }

        var done = new List<(string, string)>();
        for (int i = 0; i < items.Count; i++)
            if (finals[i] is { } f) done.Add((items[i].Path, f));
        return (done, failures);
    }
}
