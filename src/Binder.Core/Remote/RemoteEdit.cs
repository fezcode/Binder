using Binder.Core.Operations;

namespace Binder.Core.Remote;

public enum RemoteEditResult { NothingToDo, Uploaded, ServerChanged, Failed }

/// <summary>
/// How a save goes back: only if the server's copy is still the one that was opened, over it whatever it is now, or
/// beside it under a "Keep Both" name.
/// </summary>
public enum RemoteEditMode { IfUnchanged, Replace, AsCopy }

/// <summary>
/// A server file opened for editing: a local copy whose saves are uploaded back. The server's copy is never replaced
/// silently when it changed since it was opened (or last uploaded); that answers <see cref="RemoteEditResult.ServerChanged"/>
/// and the app asks. Uploads go through <see cref="RemoteTransfer"/> (part file, then renamed into place).
/// </summary>
public sealed class RemoteEdit(RemoteLocation remote, string localFile, DateTime serverModifiedUtc, long serverSize)
{
    public RemoteLocation Remote { get; } = remote;
    public string LocalFile { get; } = localFile;
    private DateTime baseModified = serverModifiedUtc;
    private long baseSize = serverSize;
    private DateTime localSynced = File.GetLastWriteTimeUtc(localFile);

    /// <summary>The local copy was saved since it was downloaded or last uploaded.</summary>
    public bool LocalChanged => File.Exists(LocalFile) && File.GetLastWriteTimeUtc(LocalFile) != localSynced;

    public async Task<(RemoteEditResult Result, string? Message)> UploadAsync(IRemoteFs fs, RemoteEditMode mode, CancellationToken ct)
    {
        if (!LocalChanged) return (RemoteEditResult.NothingToDo, null);
        if (Remote.Parent is not { } folder) return (RemoteEditResult.Failed, "This file has no folder on the server.");
        try
        {
            if (mode == RemoteEditMode.IfUnchanged && await fs.StatAsync(Remote.Path, ct) is { } now
                && (now.Size != baseSize || Math.Abs((now.Modified - baseModified).TotalSeconds) >= 1))
                return (RemoteEditResult.ServerChanged, null);

            DateTime savedAt = File.GetLastWriteTimeUtc(LocalFile);
            var answer = mode == RemoteEditMode.AsCopy ? Resolution.KeepBoth : Resolution.Replace;
            var result = await RemoteTransfer.RunAsync(TransferKind.Copy, [LocalFile], folder.Format(),
                (_, _) => Task.FromResult(fs), new Always(answer), null, ct);
            if (result.Refusal is { } refusal) return (RemoteEditResult.Failed, refusal);
            if (result.Result.Failures is [var failure, ..]) return (RemoteEditResult.Failed, failure.Message);
            localSynced = savedAt;
            if (mode != RemoteEditMode.AsCopy && await fs.StatAsync(Remote.Path, ct) is { } uploaded)
            {
                // The server now holds this version: the next save compares against it.
                baseModified = uploaded.Modified;
                baseSize = uploaded.Size;
            }
            return (RemoteEditResult.Uploaded, null);
        }
        catch (RemoteException e) { return (RemoteEditResult.Failed, e.Message); }
    }

    private sealed class Always(Resolution answer) : IClashResolver
    {
        public Task<(Resolution Choice, bool ApplyToAll)> ResolveAsync(Clash clash, CancellationToken ct) => Task.FromResult((answer, true));
    }
}
