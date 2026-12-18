namespace Binder.Core.Remote;

/// <summary>What a transfer needs to know about an item on either side.</summary>
/// <param name="FolderLink">A link to a folder: never followed.</param>
/// <param name="IsLink">Any link. A link on a server is never deleted, renamed or replaced: SFTP libraries resolve the
/// path first, so the change would land on what the link points to.</param>
internal sealed record SpotInfo(string Name, bool IsFolder, bool FolderLink, long Size, DateTime ModifiedUtc, bool IsLink = false)
{
    public static string LinkLeft(string name) => $"“{name}” is a link. Binder leaves links on servers alone: changing one could change what it points to.";
}

/// <summary>
/// A place a transfer reads from or writes to: a local path or a path on a server. Children are only ever made from
/// names that passed Binder's own checks (<see cref="RemoteNames"/>), never from paths a server sent.
/// </summary>
internal abstract class Spot
{
    /// <summary>The location string the rest of Binder uses (local path or sftp://…).</summary>
    public abstract string Id { get; }
    public abstract string Name { get; }
    public abstract bool IsRemote { get; }
    /// <summary>For remote spots, the server (one connection); null for local.</summary>
    public abstract string? Server { get; }
    /// <summary>Same side and same server: a move can be a rename.</summary>
    public bool SameStore(Spot other) => IsRemote == other.IsRemote && Server == other.Server;
    /// <summary>Names compare case-insensitively on Windows, exactly on servers.</summary>
    public StringComparer NameComparer => IsRemote ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase;

    /// <summary>The child for a name, or null with why it can't exist here.</summary>
    public abstract Spot? Child(string name, out string? problem);
    public abstract bool IsInside(Spot folder);
    public abstract Task<SpotInfo?> InfoAsync(CancellationToken ct);
    /// <summary>The children, with names as the side reported them (unchecked).</summary>
    public abstract Task<IReadOnlyList<SpotInfo>> ListAsync(CancellationToken ct);
    public abstract Task<Stream> OpenReadAsync(CancellationToken ct);
    public abstract Task<Stream> CreateAsync(CancellationToken ct);
    public abstract Task RenameToAsync(Spot target, CancellationToken ct);
    public abstract Task DeleteFileAsync(CancellationToken ct);
    public abstract Task DeleteFolderAsync(CancellationToken ct);
    public abstract Task CreateFolderAsync(CancellationToken ct);
    /// <summary>Times and, for files arriving from a server, Mark-of-the-Web.</summary>
    public abstract Task FinishFileAsync(DateTime modifiedUtc, string? fromServer, CancellationToken ct);
}

internal sealed class LocalSpot(string path) : Spot
{
    public string Path { get; } = path.Length > 3 ? path.TrimEnd('\\') : path;
    public override string Id => Path;
    public override string Name => System.IO.Path.GetFileName(Path);
    public override bool IsRemote => false;
    public override string? Server => null;

    public override Spot? Child(string name, out string? problem)
    {
        problem = null;
        if (RemoteNames.LocalTarget(Path, name) is { } target)
        {
            // "PROGRA~1" names an existing item by its short (8.3) name: writing there would merge into that item.
            // (.NET lists long names only: a name that exists on disk but isn't one of them is an alias.)
            if (System.IO.Path.Exists(target)
                && !new DirectoryInfo(Path).EnumerateFileSystemInfos().Any(i => string.Equals(i.Name, name, StringComparison.OrdinalIgnoreCase)))
            {
                problem = $"“{name}” is the short name of another item here, so it was skipped.";
                return null;
            }
            return new LocalSpot(target);
        }
        problem = RemoteNames.WindowsProblem(name) is { } why ? $"“{name}” {why}." : "This name isn't safe to use here.";
        return null;
    }

    public override bool IsInside(Spot folder) => folder is LocalSpot f &&
        (string.Equals(Path, f.Path, StringComparison.OrdinalIgnoreCase) || Path.StartsWith(f.Path.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase));

    private static SpotInfo Info(FileSystemInfo i)
    {
        bool folder = i is DirectoryInfo;
        bool reparse = i.Attributes.HasFlag(FileAttributes.ReparsePoint);
        return new SpotInfo(i.Name, folder, folder && reparse, i is FileInfo f ? f.Length : 0, i.LastWriteTimeUtc, reparse);
    }

    public override Task<SpotInfo?> InfoAsync(CancellationToken ct) => Task.FromResult<SpotInfo?>(
        Directory.Exists(Path) ? Info(new DirectoryInfo(Path)) : File.Exists(Path) ? Info(new FileInfo(Path)) : null);

    public override Task<IReadOnlyList<SpotInfo>> ListAsync(CancellationToken ct) => Task.FromResult<IReadOnlyList<SpotInfo>>(
        Directory.Exists(Path) ? new DirectoryInfo(Path).EnumerateFileSystemInfos().Select(Info).ToList() : []);

    public override Task<Stream> OpenReadAsync(CancellationToken ct) =>
        Task.FromResult<Stream>(new FileStream(Path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16, useAsync: true));

    public override Task<Stream> CreateAsync(CancellationToken ct) =>
        Task.FromResult<Stream>(new FileStream(Path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1 << 16, useAsync: true)); // never over an existing file

    public override Task RenameToAsync(Spot target, CancellationToken ct)
    {
        var t = (LocalSpot)target;
        if (Directory.Exists(Path)) Directory.Move(Path, t.Path); else File.Move(Path, t.Path);
        return Task.CompletedTask;
    }

    public override Task DeleteFileAsync(CancellationToken ct) { File.Delete(Path); return Task.CompletedTask; }
    public override Task DeleteFolderAsync(CancellationToken ct) { Directory.Delete(Path); return Task.CompletedTask; }
    public override Task CreateFolderAsync(CancellationToken ct) { Directory.CreateDirectory(Path); return Task.CompletedTask; }

    public override Task FinishFileAsync(DateTime modifiedUtc, string? fromServer, CancellationToken ct)
    {
        // The mark first: writing the stream counts as a change and would reset the time.
        if (fromServer is not null) Places.MarkOfTheWeb.MarkDownloaded(Path, fromServer);
        if (modifiedUtc != default) File.SetLastWriteTimeUtc(Path, modifiedUtc);
        return Task.CompletedTask;
    }
}

internal sealed class RemoteSpot(RemoteLocation location, IRemoteFs fs) : Spot
{
    public RemoteLocation Location { get; } = location;
    public IRemoteFs Fs { get; } = fs;
    public override string Id => Location.Format();
    public override string Name => Location.Name;
    public override bool IsRemote => true;
    public override string? Server => Location.Server;

    public override Spot? Child(string name, out string? problem)
    {
        problem = null;
        if (RemoteNames.IsValid(name)) return new RemoteSpot(Location.Child(name), Fs);
        problem = name.Length == 0 ? "The server sent an item with no name." : $"“{name.Replace('\0', '?')}” isn't a name Binder can use safely.";
        return null;
    }

    public override bool IsInside(Spot folder) => folder is RemoteSpot f && f.Server == Server &&
        (Location.Path == f.Location.Path || Location.Path.StartsWith(f.Location.Path.TrimEnd('/') + "/", StringComparison.Ordinal));

    public override Task<SpotInfo?> InfoAsync(CancellationToken ct) => InfoAsync(ct, null);

    /// <param name="listings">Parent listings already read in this run (many items of one folder list it once).</param>
    public async Task<SpotInfo?> InfoAsync(CancellationToken ct, Dictionary<string, IReadOnlyList<RemoteItem>>? listings)
    {
        if (Location.Parent is not { } parent)
            return new SpotInfo("", true, false, 0, default);
        // The parent's listing tells links apart; a stat would follow them.
        string key = Server + "|" + parent.Path;
        if (listings is null || !listings.TryGetValue(key, out var listing))
        {
            listing = await Fs.ListAsync(parent.Path, ct);
            if (listings is not null) listings[key] = listing;
        }
        var item = listing.FirstOrDefault(i => i.Name == Location.Name);
        return item is null ? null : await InfoOf(parent, item, ct);
    }

    /// <summary>An entry of <paramref name="folder"/>'s listing; a link is resolved to learn what it points to.</summary>
    private async Task<SpotInfo> InfoOf(RemoteLocation folder, RemoteItem item, CancellationToken ct)
    {
        if (!item.IsLink) return new SpotInfo(item.Name, item.IsFolder, false, item.Size, item.Modified);
        RemoteItem? target = null;
        if (RemoteNames.IsValid(item.Name))
        {
            try { target = await Fs.StatAsync(folder.Child(item.Name).Path, ct); }
            catch (RemoteException) { }
        }
        return new SpotInfo(item.Name, target?.IsFolder ?? false, target?.IsFolder ?? false, target?.Size ?? 0, target?.Modified ?? item.Modified, IsLink: true);
    }

    public override async Task<IReadOnlyList<SpotInfo>> ListAsync(CancellationToken ct)
    {
        var list = new List<SpotInfo>();
        foreach (var item in await Fs.ListAsync(Location.Path, ct))
            list.Add(item.IsLink ? await InfoOf(Location, item, ct) : new SpotInfo(item.Name, item.IsFolder, false, item.Size, item.Modified));
        return list;
    }

    public override Task<Stream> OpenReadAsync(CancellationToken ct) => Fs.OpenReadAsync(Location.Path, ct);
    public override Task<Stream> CreateAsync(CancellationToken ct) => Fs.CreateAsync(Location.Path, ct);
    public override Task RenameToAsync(Spot target, CancellationToken ct) => Fs.RenameAsync(Location.Path, ((RemoteSpot)target).Location.Path, ct);
    public override Task DeleteFileAsync(CancellationToken ct) => Fs.DeleteFileAsync(Location.Path, ct);
    public override Task DeleteFolderAsync(CancellationToken ct) => Fs.DeleteFolderAsync(Location.Path, ct);
    public override Task CreateFolderAsync(CancellationToken ct) => Fs.CreateFolderAsync(Location.Path, ct);
    public override Task FinishFileAsync(DateTime modifiedUtc, string? fromServer, CancellationToken ct) =>
        modifiedUtc == default ? Task.CompletedTask : Fs.SetModifiedAsync(Location.Path, modifiedUtc, ct);
}
