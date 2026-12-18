using System.Runtime.CompilerServices;
using Binder.Core.Model;
using Binder.Core.Places;
using Binder.Core.Shell;

namespace Binder.Core.Remote;

/// <summary>
/// Search inside a server folder: walks it over SFTP (never a shell command), matching names like the local search
/// (the text anywhere in the name, any case) and the same kind, date and size filters; contents aren't searched.
/// Links to folders and hidden folders (unless shown) aren't entered, unreadable folders are skipped, and the walk
/// stops after <c>maxFolders</c> folders so a huge tree can't run for ever.
/// </summary>
public static class RemoteSearch
{
    public const int DefaultMaxFolders = 5000;

    public static async IAsyncEnumerable<SearchBatch> RunAsync(IRemoteFs fs, RemoteLocation root, SearchQuery query, bool showHidden,
        IKindProvider kinds, int maxFolders, [EnumeratorCancellation] CancellationToken ct)
    {
        var pending = new Queue<RemoteLocation>();
        pending.Enqueue(root);
        int listed = 0;
        while (pending.Count > 0 && listed < maxFolders)
        {
            ct.ThrowIfCancellationRequested();
            var folder = pending.Dequeue();
            listed++;
            IReadOnlyList<RemoteItem> items;
            try { items = await fs.ListAsync(folder.Path, ct); }
            catch (RemoteException) { continue; }
            var hits = new List<FileEntry>();
            foreach (var item in items)
            {
                if (!RemoteNames.IsValid(item.Name)) continue;
                bool hidden = item.Name.StartsWith('.');
                if (hidden && !showHidden) continue;
                var child = folder.Child(item.Name);
                bool isFolder = item.IsFolder && !item.IsLink;
                var modified = item.Modified == default ? default : DateTime.SpecifyKind(item.Modified, DateTimeKind.Utc).ToLocalTime();
                if ((query.Text.Length == 0 || item.Name.Contains(query.Text, StringComparison.OrdinalIgnoreCase))
                    && query.Matches(item.Name, item.IsFolder, modified, item.Size))
                    hits.Add(new FileEntry(child.Format(), item.Name, item.IsFolder, item.IsFolder ? null : item.Size, modified, kinds.KindOf(item.Name, item.IsFolder), hidden));
                if (isFolder) pending.Enqueue(child);
            }
            if (hits.Count > 0) yield return new SearchBatch(hits, false, "server");
        }
        yield return new SearchBatch([], true, "server");
    }
}
