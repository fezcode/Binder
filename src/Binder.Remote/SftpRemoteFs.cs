using System.Net.Sockets;
using Binder.Core.Remote;
using Renci.SshNet;
using Renci.SshNet.Common;

namespace Binder.Remote;

/// <summary>
/// <see cref="IRemoteFs"/> over SSH.NET's <see cref="SftpClient"/>: SFTP requests only, never a shell. SSH.NET resolves
/// a path (<c>realpath</c>) before deleting, renaming or changing it, and a server resolves links in that step; so before
/// any of those Binder checks the path resolves to itself, and refuses a link.
/// </summary>
internal sealed class SftpRemoteFs(SftpClient client, string server) : IRemoteFs
{
    public string HomePath { get; } = client.WorkingDirectory;

    public async Task<IReadOnlyList<RemoteItem>> ListAsync(string path, CancellationToken ct) => await Wrap(path, async () =>
    {
        var items = new List<RemoteItem>();
        await foreach (var f in client.ListDirectoryAsync(path, ct))
        {
            if (f.Name is "." or "..") continue;
            items.Add(new RemoteItem(f.Name, f.IsDirectory, f.IsSymbolicLink, f.IsDirectory ? 0 : f.Length, f.LastWriteTimeUtc));
        }
        return (IReadOnlyList<RemoteItem>)items;
    });

    public Task<RemoteItem?> StatAsync(string path, CancellationToken ct) => Wrap(path, async () =>
    {
        try
        {
            var f = await client.GetAsync(path, ct); // resolves the path first, so a link reports its target
            return (RemoteItem?)new RemoteItem(f.Name, f.IsDirectory, false, f.IsDirectory ? 0 : f.Length, f.LastWriteTimeUtc);
        }
        catch (SftpPathNotFoundException) { return null; }
    });

    public Task<Stream> OpenReadAsync(string path, CancellationToken ct) =>
        Wrap(path, async () => (Stream)await client.OpenAsync(path, FileMode.Open, FileAccess.Read, ct));

    public Task<Stream> CreateAsync(string path, CancellationToken ct) =>
        Wrap(path, async () => (Stream)await client.OpenAsync(path, FileMode.Create, FileAccess.Write, ct));

    public Task RenameAsync(string from, string to, CancellationToken ct) => Wrap(from, async () =>
    {
        await EnsureNotLinkAsync(from, ct);
        await client.RenameFileAsync(from, to, ct);
        return 0;
    });

    public Task DeleteFileAsync(string path, CancellationToken ct) => Wrap(path, async () =>
    {
        await EnsureNotLinkAsync(path, ct);
        await client.DeleteFileAsync(path, ct);
        return 0;
    });

    public Task DeleteFolderAsync(string path, CancellationToken ct) => Wrap(path, async () =>
    {
        await EnsureNotLinkAsync(path, ct);
        await client.DeleteDirectoryAsync(path, ct);
        return 0;
    });

    public Task CreateFolderAsync(string path, CancellationToken ct) => Wrap(path, async () => { await client.CreateDirectoryAsync(path, ct); return 0; });

    public Task SetModifiedAsync(string path, DateTime modifiedUtc, CancellationToken ct) => Wrap(path, async () =>
    {
        await EnsureNotLinkAsync(path, ct);
        await Task.Run(() => client.SetLastWriteTimeUtc(path, modifiedUtc), ct);
        return 0;
    });

    /// <summary>Refuses a path whose last part is a link: the library would act on what it points to.</summary>
    private async Task EnsureNotLinkAsync(string path, CancellationToken ct)
    {
        int slash = path.LastIndexOf('/');
        if (slash < 0 || path == "/") return;
        string parent = slash == 0 ? "/" : path[..slash], name = path[(slash + 1)..];
        string parentReal = (await client.GetAsync(parent, ct)).FullName.TrimEnd('/');
        string real;
        try { real = (await client.GetAsync(path, ct)).FullName; }
        catch (SftpPathNotFoundException) { return; } // nothing there: the request fails on its own
        if (real != parentReal + "/" + name)
            throw new RemoteException($"“{name}” is a link. Binder leaves links on servers alone: changing one could change what it points to.");
    }

    private async Task<T> Wrap<T>(string path, Func<Task<T>> action)
    {
        try { return await action(); }
        catch (OperationCanceledException) { throw; }
        catch (RemoteException) { throw; }
        catch (SftpPathNotFoundException e) { throw new RemoteMissingException($"“{path}” isn't there.", e); }
        catch (SftpPermissionDeniedException e) { throw new RemoteException($"Permission denied: {path}", e); }
        catch (Exception e) when (e is SshConnectionException or SocketException or ObjectDisposedException or SshOperationTimeoutException
            || (e is InvalidOperationException && !client.IsConnected))
        {
            throw new RemoteDroppedException($"The connection to {server} was lost.", e);
        }
        catch (SshException e) { throw new RemoteException($"{path}: {e.Message}", e); }
        catch (IOException e) { throw new RemoteDroppedException($"The connection to {server} was lost.", e); }
    }

    public ValueTask DisposeAsync()
    {
        try { if (client.IsConnected) client.Disconnect(); }
        catch (Exception) { /* already gone */ }
        client.Dispose();
        return ValueTask.CompletedTask;
    }
}
