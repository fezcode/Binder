namespace Binder.Core.Operations;

/// <param name="Renamed">(old path, new path) for every item that took its new name.</param>
/// <param name="Undo">One undo step for the batch (null when nothing changed).</param>
public sealed record BatchRenameResult(IReadOnlyList<(string From, string To)> Renamed, IReadOnlyList<OpFailure> Failures, UndoEntry? Undo);

public static partial class BatchRename
{
    /// <summary>
    /// Renames every planned item that changes and has no problem, through the shell, in two passes: first to a
    /// temporary name, then to the new one, so swaps and chains (a→b while b→c) never collide. An item whose second
    /// step fails is put back to its old name. Undo replays the exact steps backwards.
    /// </summary>
    public static async Task<BatchRenameResult> ApplyAsync(IReadOnlyList<RenamePlanItem> plan)
    {
        var work = plan.Where(p => p.Problem is null && p.NewName != p.OldName).ToList();
        var steps = new List<UndoEntry>();
        var failures = new List<OpFailure>();
        var parked = new List<(RenamePlanItem Item, string Temp)>();
        string tag = Guid.NewGuid().ToString("N")[..8];

        for (int i = 0; i < work.Count; i++)
        {
            var item = work[i];
            string folder = Path.GetDirectoryName(item.Path.TrimEnd('\\'))!;
            string temp = $"~binder-{tag}-{i}";
            var r = await ShellFileOperation.RenameAsync(item.Path, temp);
            if (r.Done.Count == 0) { failures.AddRange(r.Failures); continue; }
            steps.Add(new UndoEntry.Renamed(item.Path, r.Done[0].To));
            parked.Add((item, r.Done[0].To));
        }

        var renamed = new List<(string, string)>();
        foreach (var (item, temp) in parked)
        {
            var r = await ShellFileOperation.RenameAsync(temp, item.NewName);
            if (r.Done.Count > 0)
            {
                steps.Add(new UndoEntry.Renamed(temp, r.Done[0].To));
                renamed.Add((item.Path, r.Done[0].To));
                continue;
            }
            failures.AddRange(r.Failures.Select(f => f with { Path = item.Path }));
            // Never leave an item under its temporary name.
            var back = await ShellFileOperation.RenameAsync(temp, item.OldName);
            if (back.Done.Count > 0) steps.Add(new UndoEntry.Renamed(temp, back.Done[0].To));
        }

        UndoEntry? undo = renamed.Count > 0 ? new UndoEntry.Steps(renamed.Count == 1 ? "Rename" : $"Rename {renamed.Count} Items", steps) : null;
        return new BatchRenameResult(renamed, failures, undo);
    }
}
