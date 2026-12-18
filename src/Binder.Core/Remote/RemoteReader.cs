using Binder.Core.Model;
using Binder.Core.Shell;

namespace Binder.Core.Remote;

/// <summary>Reads a server folder into the list's entries. Names the server sends that aren't safe are left out.</summary>
public static class RemoteReader
{
    public static async Task<ReadResult> ReadAsync(IRemoteFs fs, RemoteLocation folder, bool showHidden, IKindProvider kinds, CancellationToken ct)
    {
        IReadOnlyList<RemoteItem> items;
        try { items = await fs.ListAsync(folder.Path, ct); }
        catch (RemoteMissingException) { return ReadResult.Missing; }
        catch (RemoteException e) { return ReadResult.Failed(e.Message); }

        var entries = new List<FileEntry>();
        var unsafeNames = new List<string>();
        foreach (var item in items)
        {
            if (!RemoteNames.IsValid(item.Name))
            {
                if (item.Name is not ("." or "..")) unsafeNames.Add(item.Name.Length == 0 ? "(no name)" : new string([.. item.Name.Select(c => char.IsControl(c) ? '?' : c)]));
                continue;
            }
            bool hidden = item.Name.StartsWith('.');
            if (hidden && !showHidden) continue;
            var child = folder.Child(item.Name);
            bool isFolder = item.IsFolder;
            long size = item.Size;
            if (item.IsLink)
            {
                RemoteItem? target = null;
                try { target = await fs.StatAsync(child.Path, ct); }
                catch (RemoteException) { }
                isFolder = target?.IsFolder ?? false;
                size = target?.Size ?? 0;
            }
            entries.Add(new FileEntry(child.Format(), item.Name, isFolder, isFolder ? null : size,
                item.Modified == default ? default : DateTime.SpecifyKind(item.Modified, DateTimeKind.Utc).ToLocalTime(),
                kinds.KindOf(item.Name, isFolder), hidden));
        }
        return new ReadResult(entries, ReadStatus.Ok) { Unsafe = unsafeNames };
    }
}
