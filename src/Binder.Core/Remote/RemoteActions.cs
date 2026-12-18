using Binder.Core.Operations;

namespace Binder.Core.Remote;

/// <summary>Delete, rename and New Folder on a server. Servers have no Recycle Bin: delete is permanent.</summary>
public static class RemoteActions
{
    /// <summary>Deletes each item (folders with everything inside; links as links, never what they point to).</summary>
    public static async Task<OpResult> DeleteAsync(IRemoteFs fs, IReadOnlyList<RemoteLocation> items, IProgress<OpProgress>? progress, CancellationToken ct)
    {
        var failures = new List<OpFailure>();
        var done = new List<(string, string)>();
        int count = 0;
        foreach (var item in items)
        {
            ct.ThrowIfCancellationRequested();
            progress?.Report(new OpProgress(count, items.Count, count, items.Count, item.Name));
            var spot = new RemoteSpot(item, fs);
            SpotInfo? info;
            try { info = await spot.InfoAsync(ct); }
            catch (RemoteException e) { failures.Add(new OpFailure(item.Format(), e.Message)); continue; }
            if (info is null) { failures.Add(new OpFailure(item.Format(), "It's no longer there.")); continue; }
            if (info.IsLink) { failures.Add(new OpFailure(item.Format(), SpotInfo.LinkLeft(item.Name))); count++; continue; }
            if (await DeleteOneAsync(fs, item, info.IsFolder && !info.FolderLink, failures, ct)) done.Add((item.Format(), ""));
            count++;
        }
        progress?.Report(new OpProgress(items.Count, items.Count, items.Count, items.Count, null));
        return new OpResult(false, failures, done);
    }

    private static async Task<bool> DeleteOneAsync(IRemoteFs fs, RemoteLocation item, bool folder, List<OpFailure> failures, CancellationToken ct)
    {
        try
        {
            if (!folder) { await fs.DeleteFileAsync(item.Path, ct); return true; }
            bool all = true;
            foreach (var child in await fs.ListAsync(item.Path, ct))
            {
                ct.ThrowIfCancellationRequested();
                if (!RemoteNames.IsValid(child.Name))
                {
                    failures.Add(new OpFailure(item.Format() + "/" + child.Name.Replace('\0', '?'), "This name isn't one Binder can use safely, so it was left."));
                    all = false;
                    continue;
                }
                if (child.IsLink)
                {
                    failures.Add(new OpFailure(item.Child(child.Name).Format(), SpotInfo.LinkLeft(child.Name)));
                    all = false;
                    continue;
                }
                if (!await DeleteOneAsync(fs, item.Child(child.Name), child.IsFolder, failures, ct)) all = false;
            }
            if (!all) return false;
            await fs.DeleteFolderAsync(item.Path, ct);
            return true;
        }
        catch (RemoteException e)
        {
            failures.Add(new OpFailure(item.Format(), e.Message));
            return false;
        }
    }

    public static async Task<OpResult> RenameAsync(IRemoteFs fs, RemoteLocation item, string newName, CancellationToken ct)
    {
        if (!RemoteNames.IsValid(newName) || newName.Trim().Length == 0)
            return Failed(item, "A name can't be empty, “.” or “..”, or contain “/”.");
        if (item.Parent is not { } parent) return Failed(item, "The top of a server can't be renamed.");
        var target = parent.Child(newName);
        try
        {
            if (await new RemoteSpot(item, fs).InfoAsync(ct) is { IsLink: true }) return Failed(item, SpotInfo.LinkLeft(item.Name));
            if (newName != item.Name && await fs.StatAsync(target.Path, ct) is not null)
                return Failed(item, $"There's already an item named “{newName}” here.");
            await fs.RenameAsync(item.Path, target.Path, ct);
            return new OpResult(false, [], [(item.Format(), target.Format())]);
        }
        catch (RemoteException e) { return Failed(item, e.Message); }
    }

    /// <summary>Makes "New folder" (or "New folder (2)"…) like a local New Folder.</summary>
    public static async Task<OpResult> NewFolderAsync(IRemoteFs fs, RemoteLocation parent, CancellationToken ct)
    {
        try
        {
            var names = (await fs.ListAsync(parent.Path, ct)).Select(i => i.Name).ToHashSet(StringComparer.Ordinal);
            var folder = parent.Child(Names.NewItemName("New folder", "", names.Contains));
            await fs.CreateFolderAsync(folder.Path, ct);
            return new OpResult(false, [], [("", folder.Format())]);
        }
        catch (RemoteException e) { return Failed(parent, e.Message); }
    }

    private static OpResult Failed(RemoteLocation item, string message) => new(false, [new OpFailure(item.Format(), message)], []);
}
