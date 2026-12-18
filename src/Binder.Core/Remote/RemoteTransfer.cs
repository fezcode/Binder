using Binder.Core.Operations;

namespace Binder.Core.Remote;

/// <param name="LocalSourcesToRecycle">For a move from this PC: the top-level local items whose whole content arrived;
/// the caller sends them to the Recycle Bin (the engine never deletes local files).</param>
/// <param name="Refusal">The transfer can't be done at all (a folder into itself); nothing ran.</param>
public sealed record RemoteTransferResult(OpResult Result, IReadOnlyList<string> LocalSourcesToRecycle, string? Refusal = null);

/// <summary>
/// Copies and moves between this PC and servers, and between servers. Clashes are asked about up front (as
/// <see cref="ConflictPlanner"/> does); each file is written under a temporary ".binderpart" name and renamed into place,
/// so a failed or cancelled file never leaves a partial copy under its real name. Names from servers are checked by
/// <see cref="RemoteNames"/> before they become paths on either side; links to folders are never followed.
/// </summary>
public static class RemoteTransfer
{
    public const string PartSuffix = ".binderpart";
    private const int Buffer = 256 * 1024;
    private const long ReportEvery = 1024 * 1024;
    private const long ReportAfterMs = 500; // a slow link still shows signs of life (the stall warning waits for 10 s)

    /// <param name="sources">Local paths or sftp:// locations.</param>
    /// <param name="destination">A local folder or an sftp:// folder.</param>
    /// <param name="open">The connection for a server (the caller owns sessions).</param>
    public static async Task<RemoteTransferResult> RunAsync(TransferKind kind, IReadOnlyList<string> sources, string destination,
        Func<RemoteLocation, CancellationToken, Task<IRemoteFs>> open, IClashResolver resolver, IProgress<OpProgress>? progress, CancellationToken ct)
    {
        var connections = new Dictionary<string, IRemoteFs>(StringComparer.Ordinal);
        async Task<Spot> SpotFor(string id)
        {
            if (RemoteLocation.Parse(id) is not { } where)
                return Places.Location.IsRemote(id) ? throw new RemoteException($"“{id}” isn't a server address Binder understands.") : new LocalSpot(id);
            if (!connections.TryGetValue(where.Server, out var fs)) connections[where.Server] = fs = await open(where, ct);
            return new RemoteSpot(where, fs);
        }

        if (sources.Any(Places.Location.IsRemote) && !sources.All(Places.Location.IsRemote))
            return new RemoteTransferResult(OpResult.Empty, [], "Items from this PC and items from a server can't be copied or moved together.");
        var dest = await SpotFor(destination);
        var run = new Run(kind, dest, resolver, progress, ct);
        var tops = new List<(Spot Spot, SpotInfo Info)>();
        var listings = new Dictionary<string, IReadOnlyList<RemoteItem>>(StringComparer.Ordinal);
        foreach (var id in sources)
        {
            var spot = await SpotFor(id);
            SpotInfo? info;
            try { info = spot is RemoteSpot remote ? await remote.InfoAsync(ct, listings) : await spot.InfoAsync(ct); }
            catch (Exception e) when (IsItemError(e)) { run.Fail(spot.Id, Message(e)); continue; }
            if (info is null) { run.Fail(spot.Id, "It's no longer there."); continue; }
            if (info.IsFolder && !info.FolderLink && spot.SameStore(dest) && dest.IsInside(spot))
                return new RemoteTransferResult(OpResult.Empty, [], $"You can't {(kind == TransferKind.Copy ? "copy" : "move")} a folder into itself.");
            tops.Add((spot, info));
        }

        await run.PlanAndRunAsync(tops);
        return new RemoteTransferResult(new OpResult(false, run.Failures, run.Done), run.Recycle);
    }

    /// <summary>Anything but cancellation fails just the item: a real SFTP stream throws the SSH library's own
    /// exceptions when a connection dies, and those must still clean up and be reported.</summary>
    internal static bool IsItemError(Exception e) => e is not (OperationCanceledException or OutOfMemoryException);

    internal static string Message(Exception e) => e switch
    {
        UnauthorizedAccessException => "Access was denied.",
        _ => e.Message,
    };

    private abstract class Node(Spot source, SpotInfo info, Spot target)
    {
        public Spot Source { get; } = source;
        public SpotInfo Info { get; } = info;
        public Spot Target { get; } = target;
    }

    private sealed class FileNode(Spot source, SpotInfo info, Spot target, Spot destFolder, bool overwrite) : Node(source, info, target)
    {
        public Spot DestFolder { get; } = destFolder;
        public bool Overwrite { get; } = overwrite;
        /// <summary>The temporary name it is written under: one nothing else in the folder has.</summary>
        public string PartName { get; init; } = target.Name + PartSuffix;
    }

    private sealed class FolderNode(Spot source, SpotInfo info, Spot target, bool isNew) : Node(source, info, target)
    {
        public bool IsNew { get; } = isNew;
        public List<Node> Children { get; } = [];
        /// <summary>Something below was skipped or can't be copied: the source folder must stay after a move.</summary>
        public bool Incomplete { get; set; }
        public long Bytes;
        public int Files;
    }

    private sealed class Run(TransferKind kind, Spot dest, IClashResolver resolver, IProgress<OpProgress>? progress, CancellationToken ct)
    {
        public List<OpFailure> Failures { get; } = [];
        public List<(string From, string To)> Done { get; } = [];
        public List<string> Recycle { get; } = [];
        private readonly Dictionary<bool, Resolution> applyToAll = [];
        private long totalBytes, doneBytes, lastReported = long.MinValue;
        private int totalFiles, doneFiles;
        private readonly System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();
        private long lastReportedAt;

        public void Fail(string path, string message) => Failures.Add(new OpFailure(path, message));

        public async Task PlanAndRunAsync(List<(Spot Spot, SpotInfo Info)> tops)
        {
            var roots = new List<(Node? Node, bool Complete)>();
            var claimed = new HashSet<string>(dest.NameComparer);
            var existing = await ListingAsync(dest, exists: true);
            foreach (var (spot, info) in tops)
            {
                var (node, complete) = await PlanAsync(spot, info, dest, existing, claimed, topLevel: true);
                roots.Add((node, complete));
            }
            Report(null, force: true);
            foreach (var (node, complete) in roots)
            {
                if (node is null) continue;
                bool ok = await ExecuteAsync(node);
                if (!ok) continue;
                Done.Add((node.Source.Id, node.Target.Id));
                if (kind == TransferKind.Move && complete && !node.Source.IsRemote) Recycle.Add(node.Source.Id);
            }
            Report(null, force: true);
        }

        private async Task<Dictionary<string, SpotInfo>> ListingAsync(Spot folder, bool exists)
        {
            var map = new Dictionary<string, SpotInfo>(folder.NameComparer);
            if (!exists) return map;
            foreach (var i in await folder.ListAsync(ct)) map.TryAdd(i.Name, i);
            return map;
        }

        private static string? ParentId(Spot s) => s switch
        {
            LocalSpot l => Path.GetDirectoryName(l.Path) is { } p && p.Length > 3 ? p.TrimEnd('\\') : Path.GetDirectoryName(l.Path),
            RemoteSpot r => r.Location.Parent?.Format(),
            _ => null,
        };

        /// <summary>Plans one item into <paramref name="folder"/>; returns its node (null = nothing to do) and whether all of it is included.</summary>
        private async Task<(Node? Node, bool Complete)> PlanAsync(Spot source, SpotInfo info, Spot folder, Dictionary<string, SpotInfo> existing,
            HashSet<string> claimed, bool topLevel)
        {
            ct.ThrowIfCancellationRequested();
            if (info.FolderLink)
            {
                Fail(source.Id, $"“{info.Name}” is a link to a folder; links aren't followed.");
                return (null, false);
            }
            string name = info.Name;
            bool taken(string n) => claimed.Contains(n) || existing.ContainsKey(n);

            if (topLevel && source.SameStore(folder) && ParentId(source) is { } parent && folder.Id == parent)
            {
                if (kind == TransferKind.Move) return (null, false); // moving onto itself does nothing
                name = Names.CopyName(name, taken);
            }

            var target = folder.Child(name, out var problem);
            if (target is null) { Fail(source.Id, problem!); return (null, false); }

            if (!taken(name))
            {
                claimed.Add(name);
                return await NewAsync(source, info, target, folder, taken, claimed);
            }

            bool onDisk = existing.TryGetValue(name, out var there);
            bool linkThere = onDisk && there!.IsLink && folder.IsRemote; // never replaced or merged into: see SpotInfo.IsLink
            // Something this run already puts at that name (case twins into Windows) is never replaced: it would
            // overwrite a copy made moments before, and on a move its source is already gone.
            bool ours = claimed.Contains(name);
            bool bothFolders = onDisk && !linkThere && !ours && info.IsFolder && there!.IsFolder;
            bool canReplace = onDisk && !linkThere && !ours && info.IsFolder == there!.IsFolder;
            var choice = await AskAsync(new Clash(source.Id, target.Id, bothFolders, canReplace));
            if (!canReplace && choice is Resolution.Replace or Resolution.Merge) choice = Resolution.KeepBoth;
            switch (choice)
            {
                case Resolution.Skip:
                    return (null, false);
                case Resolution.KeepBoth:
                    string other = Names.KeepBothName(name, taken);
                    var otherTarget = folder.Child(other, out problem);
                    if (otherTarget is null) { Fail(source.Id, problem!); return (null, false); }
                    claimed.Add(other);
                    return await NewAsync(source, info, otherTarget, folder, taken, claimed);
                case Resolution.Merge or Resolution.Replace when bothFolders:
                    claimed.Add(name);
                    var merge = new FolderNode(source, info, target, isNew: false);
                    await PlanChildrenAsync(merge, exists: true);
                    return (merge, !merge.Incomplete);
                default: // Replace: a file over a file
                    claimed.Add(name);
                    AddFile(info);
                    return (new FileNode(source, info, target, folder, overwrite: true) { PartName = PartName(name, taken, claimed) }, true);
            }
        }

        private static string PartName(string name, Func<string, bool> taken, HashSet<string> claimed)
        {
            string part = name + PartSuffix;
            for (int n = 2; taken(part); n++) part = $"{name}{PartSuffix}{n}";
            claimed.Add(part);
            return part;
        }

        private async Task<(Node, bool)> NewAsync(Spot source, SpotInfo info, Spot target, Spot folder, Func<string, bool> taken, HashSet<string> claimed)
        {
            if (!info.IsFolder)
            {
                AddFile(info);
                return (new FileNode(source, info, target, folder, overwrite: false) { PartName = PartName(target.Name, taken, claimed) }, true);
            }
            var node = new FolderNode(source, info, target, isNew: true);
            await PlanChildrenAsync(node, exists: false);
            return (node, !node.Incomplete);
        }

        private async Task PlanChildrenAsync(FolderNode node, bool exists)
        {
            long bytesBefore = totalBytes;
            int filesBefore = totalFiles;
            IReadOnlyList<SpotInfo> children;
            try { children = await node.Source.ListAsync(ct); }
            catch (Exception e) when (IsItemError(e)) { Fail(node.Source.Id, Message(e)); node.Incomplete = true; return; }
            var existing = await ListingAsync(node.Target, exists);
            var claimed = new HashSet<string>(node.Target.NameComparer);
            foreach (var child in children.OrderBy(c => c.Name, StringComparer.Ordinal))
            {
                var spot = node.Source.Child(child.Name, out var problem);
                if (spot is null)
                {
                    Fail(node.Source.Id + (node.Source.IsRemote ? "/" : "\\") + child.Name.Replace('\0', '?'), problem!);
                    node.Incomplete = true;
                    continue;
                }
                var (c, complete) = await PlanAsync(spot, child, node.Target, existing, claimed, topLevel: false);
                if (c is not null) node.Children.Add(c);
                if (!complete) node.Incomplete = true;
            }
            node.Bytes = totalBytes - bytesBefore;
            node.Files = totalFiles - filesBefore;
        }

        private void AddFile(SpotInfo info) { totalBytes += info.Size; totalFiles++; }

        private async Task<Resolution> AskAsync(Clash clash)
        {
            if (applyToAll.TryGetValue(clash.BothFolders, out var remembered)) return remembered;
            var (choice, all) = await resolver.ResolveAsync(clash, ct);
            if (all) applyToAll[clash.BothFolders] = choice;
            return choice;
        }

        private bool RenameMove(Node node) => kind == TransferKind.Move && node.Source.SameStore(node.Target);

        private async Task<bool> ExecuteAsync(Node node)
        {
            ct.ThrowIfCancellationRequested();
            return node switch
            {
                FileNode f => await FileAsync(f),
                FolderNode d => await FolderAsync(d),
                _ => false,
            };
        }

        private async Task<bool> FolderAsync(FolderNode node)
        {
            if (RenameMove(node) && node.IsNew)
            {
                try { await node.Source.RenameToAsync(node.Target, ct); }
                catch (Exception e) when (IsItemError(e)) { Fail(node.Source.Id, Message(e)); return false; }
                doneBytes += node.Bytes;
                doneFiles += node.Files;
                Report(node.Info.Name, force: true);
                return true;
            }
            if (node.IsNew)
            {
                try { await node.Target.CreateFolderAsync(ct); }
                catch (Exception e) when (IsItemError(e)) { Fail(node.Source.Id, Message(e)); return false; }
            }
            bool all = !node.Incomplete;
            foreach (var child in node.Children)
                if (!await ExecuteAsync(child)) all = false;
            if (kind == TransferKind.Move && all && node.Source.IsRemote)
            {
                try { await node.Source.DeleteFolderAsync(ct); }
                catch (Exception e) when (IsItemError(e)) { Fail(node.Source.Id, Message(e)); return false; }
            }
            return all;
        }

        private async Task<bool> FileAsync(FileNode node)
        {
            if (RenameMove(node))
            {
                if (node.Info.IsLink && node.Source.IsRemote) { Fail(node.Source.Id, SpotInfo.LinkLeft(node.Info.Name)); return false; }
                try
                {
                    if (node.Overwrite) await node.Target.DeleteFileAsync(ct);
                    await node.Source.RenameToAsync(node.Target, ct);
                }
                catch (Exception e) when (IsItemError(e)) { Fail(node.Source.Id, Message(e)); return false; }
                doneBytes += node.Info.Size;
                doneFiles++;
                Report(node.Info.Name, force: true);
                return true;
            }

            var part = node.DestFolder.Child(node.PartName, out var problem);
            if (part is null) { Fail(node.Source.Id, problem!); return false; }
            long before = doneBytes, copied = 0;
            bool wrote = false;
            try
            {
                await using (var input = await node.Source.OpenReadAsync(ct))
                if (part is RemoteSpot server)
                {
                    // To a server: the library's upload keeps requests in flight (several times faster than a stream).
                    wrote = true;
                    long sent = 0;
                    Report(node.Info.Name, force: true);
                    await server.Fs.UploadAsync(input, server.Location.Path, total =>
                    {
                        doneBytes += total - sent;
                        copied += total - sent;
                        sent = total;
                        Report(node.Info.Name, force: false);
                    }, ct);
                    ct.ThrowIfCancellationRequested();
                }
                else
                {
                    wrote = true;
                    await using var output = await part.CreateAsync(ct);
                    var buffer = new byte[Buffer];
                    int n;
                    Report(node.Info.Name, force: true);
                    while ((n = await input.ReadAsync(buffer, ct)) > 0)
                    {
                        await output.WriteAsync(buffer.AsMemory(0, n), ct);
                        doneBytes += n;
                        copied += n;
                        Report(node.Info.Name, force: false);
                        ct.ThrowIfCancellationRequested();
                    }
                }
                // A move removes its source only once the whole file arrived (the size the listing promised).
                if (kind == TransferKind.Move && copied != node.Info.Size)
                    throw new RemoteException($"Only {copied:N0} of {node.Info.Size:N0} bytes arrived, so the original was kept.");
                if (node.Overwrite)
                {
                    try { await node.Target.DeleteFileAsync(ct); }
                    catch (RemoteMissingException) { }
                    catch (FileNotFoundException) { }
                }
                await part.RenameToAsync(node.Target, ct);
                wrote = false;
                await node.Target.FinishFileAsync(node.Info.ModifiedUtc, node.Source.IsRemote && !node.Target.IsRemote ? node.Source.Id : null, ct);
            }
            catch (Exception e) when (IsItemError(e) || e is OperationCanceledException)
            {
                if (wrote) await RemovePartAsync(part);
                doneBytes = before + node.Info.Size; // keep the totals adding up
                if (e is OperationCanceledException) throw;
                Fail(node.Source.Id, Message(e));
                doneFiles++;
                Report(node.Info.Name, force: true);
                return false;
            }
            doneFiles++;
            Report(node.Info.Name, force: true);
            if (kind == TransferKind.Move && node.Source.IsRemote)
            {
                if (node.Info.IsLink) { Fail(node.Source.Id, SpotInfo.LinkLeft(node.Info.Name)); return false; }
                try { await node.Source.DeleteFileAsync(ct); }
                catch (Exception e) when (IsItemError(e)) { Fail(node.Source.Id, Message(e)); return false; }
            }
            return true;
        }

        private static async Task RemovePartAsync(Spot part)
        {
            try { await part.DeleteFileAsync(CancellationToken.None); }
            catch (Exception e) when (IsItemError(e)) { /* nothing there, or the connection is gone */ }
        }

        private void Report(string? name, bool force)
        {
            if (progress is null) return;
            long now = clock.ElapsedMilliseconds;
            if (!force && doneBytes - lastReported < ReportEvery && now - lastReportedAt < ReportAfterMs) return;
            lastReported = doneBytes;
            lastReportedAt = now;
            progress.Report(new OpProgress(doneBytes, totalBytes, doneFiles, totalFiles, name));
        }
    }
}
