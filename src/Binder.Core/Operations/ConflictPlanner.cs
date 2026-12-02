namespace Binder.Core.Operations;

public enum TransferKind { Copy, Move }

/// <summary>Merge applies to a folder landing on a folder of the same name.</summary>
public enum Resolution { Replace, Skip, KeepBoth, Merge }

/// <param name="CanReplace">False when Replace would be destructive or meaningless: a file and a folder with the
/// same name, or a clash with another item of this same operation (not yet on disk). Only Keep Both / Skip then.</param>
public sealed record Clash(string Source, string Existing, bool BothFolders, bool CanReplace = true);

/// <summary>Asks the user what to do about one clash (the app shows Binder's Finder-style prompt).</summary>
public interface IClashResolver
{
    Task<(Resolution Choice, bool ApplyToAll)> ResolveAsync(Clash clash, CancellationToken ct);
}

public sealed record PlannedOp(TransferKind Kind, string Source, string DestinationFolder, string? NewName, bool Overwrite);

/// <param name="Refusal">Non-null: nothing may run; show this to the user.</param>
/// <param name="FoldersToRemoveAfterMove">Source folders merged by a move; recycle each only if it ends up empty.</param>
public sealed record TransferPlan(IReadOnlyList<PlannedOp> Ops, string? Refusal, IReadOnlyList<string> FoldersToRemoveAfterMove);

/// <summary>
/// Turns "copy/move these into that folder" into a flat list of operations, asking about every name clash
/// before anything runs. Only items the user resolved as Replace may overwrite.
/// </summary>
public static class ConflictPlanner
{
    private static readonly StringComparer Paths = StringComparer.OrdinalIgnoreCase;

    public static async Task<TransferPlan> PlanAsync(TransferKind kind, IReadOnlyList<string> sources, string destinationFolder,
        IClashResolver resolver, CancellationToken ct)
    {
        string dest = Trim(destinationFolder);
        foreach (var source in sources.Where(Directory.Exists))
        {
            string s = Trim(source);
            if (Paths.Equals(s, dest) || dest.StartsWith(s + "\\", StringComparison.OrdinalIgnoreCase))
            {
                string verb = kind == TransferKind.Copy ? "copy" : "move";
                return new TransferPlan([], $"You can't {verb} a folder into itself.", []);
            }
        }

        var state = new State(kind, resolver, ct);
        await state.AddAsync(sources.Select(Trim), dest, topLevel: true);
        return new TransferPlan(state.Ops, null, state.RemoveAfter);
    }

    private static string Trim(string path) => path.Length > 3 ? path.TrimEnd('\\') : path;

    private sealed class State(TransferKind kind, IClashResolver resolver, CancellationToken ct)
    {
        public List<PlannedOp> Ops { get; } = [];
        public List<string> RemoveAfter { get; } = [];
        private readonly HashSet<string> claimed = new(Paths); // names this plan will create
        // "Apply to all" answers, kept separately for file clashes and folder clashes.
        private readonly Dictionary<bool, Resolution> applyToAll = [];

        private bool Taken(string folder, string name) =>
            claimed.Contains(Path.Combine(folder, name)) || Path.Exists(Path.Combine(folder, name));

        public async Task AddAsync(IEnumerable<string> sources, string dest, bool topLevel)
        {
            foreach (var source in sources)
            {
                ct.ThrowIfCancellationRequested();
                string name = Path.GetFileName(source);
                bool sameFolder = topLevel && Paths.Equals(Path.GetDirectoryName(source), dest);

                if (sameFolder)
                {
                    if (kind == TransferKind.Move) continue; // moving onto itself does nothing
                    string copyName = Names.CopyName(name, n => Taken(dest, n));
                    Claim(dest, copyName, source, copyName, overwrite: false);
                    continue;
                }

                string existing = Path.Combine(dest, name);
                if (!Path.Exists(existing) && !claimed.Contains(existing))
                {
                    Claim(dest, name, source, null, overwrite: false);
                    continue;
                }

                bool onDisk = Path.Exists(existing);
                bool sourceIsFolder = Directory.Exists(source), existingIsFolder = Directory.Exists(existing);
                bool bothFolders = onDisk && sourceIsFolder && existingIsFolder;
                bool canReplace = onDisk && sourceIsFolder == existingIsFolder;
                var choice = await AskAsync(new Clash(source, existing, bothFolders, canReplace));
                if (!canReplace && choice is Resolution.Replace or Resolution.Merge) choice = Resolution.KeepBoth;
                switch (choice)
                {
                    case Resolution.Skip:
                        break;
                    case Resolution.KeepBoth:
                        string other = Names.KeepBothName(name, n => Taken(dest, n));
                        Claim(dest, other, source, other, overwrite: false);
                        break;
                    case Resolution.Merge or Resolution.Replace when bothFolders:
                        // Folders never get replaced wholesale: their contents merge, and inner clashes are asked too.
                        var children = Directory.EnumerateFileSystemEntries(source).OrderBy(p => p, Paths).ToList();
                        await AddAsync(children, existing, topLevel: false);
                        if (kind == TransferKind.Move) RemoveAfter.Add(source);
                        break;
                    default: // Replace: a file over a file on disk (canReplace guarantees it)
                        Ops.Add(new PlannedOp(kind, source, dest, null, Overwrite: true));
                        break;
                }
            }
        }

        private void Claim(string dest, string finalName, string source, string? newName, bool overwrite)
        {
            claimed.Add(Path.Combine(dest, finalName));
            Ops.Add(new PlannedOp(kind, source, dest, newName, overwrite));
        }

        private async Task<Resolution> AskAsync(Clash clash)
        {
            if (applyToAll.TryGetValue(clash.BothFolders, out var remembered)) return remembered;
            var (choice, forAll) = await resolver.ResolveAsync(clash, ct);
            if (forAll) applyToAll[clash.BothFolders] = choice;
            return choice;
        }
    }
}
