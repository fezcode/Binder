using Binder.Core.Operations;
using Binder.Core.Places;
using Binder.Core.Remote;

namespace Binder.Operations;

/// <summary>Operations that involve a server: the same rows, details, toasts, prompts and problem reports as local ones.</summary>
internal sealed partial class OperationsController
{
    private const string ServersOff = "Servers are turned off. Turn them on in Settings > Servers.";

    /// <summary>Keeps each server involved connected and gives a token that also stops when Servers are turned off.</summary>
    private static (IDisposable Scope, CancellationToken Token) BeginRemote(IEnumerable<string> places, CancellationToken ct)
    {
        var (scope, token) = RemoteGate.BeginOperation(ct);
        var holds = places.Select(RemoteLocation.Parse).OfType<RemoteLocation>().DistinctBy(l => l.Server).Select(RemoteGate.Hold).ToList();
        return (new Both(scope, holds), token);
    }

    private sealed class Both(IDisposable scope, List<IDisposable> holds) : IDisposable
    {
        public void Dispose() { foreach (var h in holds) h.Dispose(); scope.Dispose(); }
    }

    /// <summary>Copy or move with a server on either side (or both). A move from this PC sends the originals to the
    /// Recycle Bin once the server has all of them; nothing is recorded for Undo.</summary>
    private Task RemoteTransferAsync(TransferKind kind, IReadOnlyList<string> sources, string destination) =>
        RunAsync(kind == TransferKind.Copy ? "Copying" : "Moving", watch: true, subject: OperationText.Subject(sources),
            measure: sources.Where(s => !Location.IsRemote(s)).ToList(),
            route: $"from {Place(Parents(sources).FirstOrDefault())} to {Place(destination)}", touched: [destination, .. Parents(sources)], work: async (progress, ct) =>
        {
            if (!RemoteGate.On) { Fail("Servers are turned off", ServersOff); return []; }
            var (scope, token) = BeginRemote([destination, .. sources], ct);
            using (scope)
            {
                RemoteTransferResult result;
                try { result = await Task.Run(() => RemoteTransfer.RunAsync(kind, sources, destination, RemoteGate.OpenAsync, this, progress, token), token); }
                catch (Exception e) when (e is not OperationCanceledException) { Fail(kind == TransferKind.Copy ? "Couldn't copy" : "Couldn't move", e.Message); if (e is not RemoteException) App.Log("remote transfer", e); return []; }
                if (result.Refusal is { } refusal) { Fail(kind == TransferKind.Copy ? "This can't be copied here" : "This can't be moved here", refusal); return []; }
                Report(result.Result, kind == TransferKind.Copy ? "copied" : "moved");
                if (result.LocalSourcesToRecycle.Count > 0)
                    Report(await ShellFileOperation.DeleteAsync(result.LocalSourcesToRecycle, permanent: false, null, CancellationToken.None), "moved to the Recycle Bin"); // they all arrived: finish the move
                return result.Result.Done.Select(d => d.To).ToList();
            }
        });

    /// <summary>Deletes items on a server, after a warning that it can't be undone (servers have no Recycle Bin).</summary>
    public async Task DeleteRemoteAsync(IReadOnlyList<string> paths)
    {
        var items = paths.Select(RemoteLocation.Parse).OfType<RemoteLocation>().ToList();
        if (items.Count == 0) return;
        if (!await Dialogs.ConfirmRemoteDeleteAsync(host.XamlRoot, items.Count, items[0].Name, items[0].Host)) return;
        await RunAsync("Deleting", watch: true, subject: OperationText.Subject(paths), route: $"in {Place(Parents(paths).FirstOrDefault())}",
            touched: Parents(paths), work: async (progress, ct) =>
        {
            if (!RemoteGate.On) { Fail("Servers are turned off", ServersOff); return []; }
            var (scope, token) = BeginRemote(paths, ct);
            using (scope)
            {
                foreach (var server in items.GroupBy(i => i.Server))
                {
                    try
                    {
                        var fs = await RemoteGate.OpenAsync(server.First(), token);
                        Report(await Task.Run(() => RemoteActions.DeleteAsync(fs, server.ToList(), progress, token), token), "deleted");
                    }
                    catch (Exception e) when (e is not OperationCanceledException) { Fail("Couldn't delete", e.Message); }
                }
                return [];
            }
        });
    }

    private async Task<string?> RemoteRenameAsync(RemoteLocation item, string newName)
    {
        if (newName == item.Name) return item.Format();
        string? renamed = null;
        await RunAsync("Renaming", subject: OperationText.Subject([item.Format()]), touched: Parents([item.Format()]), work: async (_, ct) =>
        {
            if (!RemoteGate.On) { Fail("Servers are turned off", ServersOff); return []; }
            var (scope, token) = BeginRemote([item.Format()], ct);
            using (scope)
            {
                try
                {
                    var fs = await RemoteGate.OpenAsync(item, token);
                    var result = await RemoteActions.RenameAsync(fs, item, newName, token);
                    Report(result, "renamed");
                    if (result.Done.Count == 0) return [];
                    renamed = result.Done[0].To;
                    return [renamed];
                }
                catch (Exception e) when (e is not OperationCanceledException) { Fail("Couldn't rename", e.Message); return []; }
            }
        });
        return renamed;
    }

    private async Task<string?> RemoteNewFolderAsync(RemoteLocation folder)
    {
        string? created = null;
        await RunAsync("Creating folder", touched: [folder.Format()], work: async (_, ct) =>
        {
            if (!RemoteGate.On) { Fail("Servers are turned off", ServersOff); return []; }
            var (scope, token) = BeginRemote([folder.Format()], ct);
            using (scope)
            {
                try
                {
                    var result = await RemoteActions.NewFolderAsync(await RemoteGate.OpenAsync(folder, token), folder, token);
                    Report(result, "created");
                    if (result.Done.Count == 0) return [];
                    created = result.Done[0].To;
                    return [created];
                }
                catch (Exception e) when (e is not OperationCanceledException) { Fail("Couldn't create the folder", e.Message); return []; }
            }
        });
        return created;
    }

    /// <summary>
    /// Downloads a server file into a fresh temporary folder (as an operation, with progress) for opening, and returns
    /// what's needed to send saves back (<see cref="RemoteEdit"/>): the copy is the user's to edit.
    /// </summary>
    public async Task<RemoteEdit?> OpenForEditAsync(string remoteFile)
    {
        if (RemoteLocation.Parse(remoteFile) is not { } where) return null;
        string folder = Path.Combine(RemoteTemp.Root, Path.GetRandomFileName().Replace(".", "")[..8]);
        Directory.CreateDirectory(folder);
        RemoteEdit? edit = null;
        await RunAsync("Downloading", watch: true, subject: OperationText.Subject([remoteFile]), touched: [], work: async (progress, ct) =>
        {
            if (!RemoteGate.On) { Fail("Servers are turned off", ServersOff); return []; }
            var (scope, token) = BeginRemote([remoteFile], ct);
            using (scope)
            {
                try
                {
                    var result = await Task.Run(() => RemoteTransfer.RunAsync(TransferKind.Copy, [remoteFile], folder, RemoteGate.OpenAsync, this, progress, token), token);
                    Report(result.Result, "downloaded");
                    if (result.Result.Done is [var done] && await (await RemoteGate.OpenAsync(where, token)).StatAsync(where.Path, token) is { } now)
                        edit = new RemoteEdit(where, done.To, now.Modified, now.Size);
                }
                catch (Exception e) when (e is not OperationCanceledException) { Fail("Couldn't download", e.Message); }
                return [];
            }
        });
        return edit;
    }

    /// <summary>Sends a saved edit back. When the server's copy changed since it was opened, asks what to do.</summary>
    public async Task SaveRemoteEditAsync(RemoteEdit edit, RemoteEditMode mode = RemoteEditMode.IfUnchanged)
    {
        var outcome = RemoteEditResult.NothingToDo;
        string id = edit.Remote.Format();
        await RunAsync("Saving to server", subject: OperationText.Subject([id]), touched: Parents([id]), work: async (_, ct) =>
        {
            if (!RemoteGate.On) { Fail("Servers are turned off", ServersOff + " Your edit is kept in " + edit.LocalFile); return []; }
            var (scope, token) = BeginRemote([id], ct);
            using (scope)
            {
                try
                {
                    var fs = await RemoteGate.OpenAsync(edit.Remote, token);
                    var (result, message) = await Task.Run(() => edit.UploadAsync(fs, mode, token), token);
                    outcome = result;
                    if (result == RemoteEditResult.Failed) Fail($"Couldn't save “{edit.Remote.Name}” to the server", (message ?? "") + " Your edit is kept in " + edit.LocalFile + "; saving again tries again.");
                    return result == RemoteEditResult.Uploaded ? [id] : [];
                }
                catch (Exception e) when (e is not OperationCanceledException) { Fail($"Couldn't save “{edit.Remote.Name}” to the server", e.Message); return []; }
            }
        });
        if (outcome == RemoteEditResult.ServerChanged && await Dialogs.AskRemoteEditConflictAsync(host.XamlRoot, edit.Remote.Name, edit.Remote.Host) is { } choice)
            await SaveRemoteEditAsync(edit, choice);
    }
}
