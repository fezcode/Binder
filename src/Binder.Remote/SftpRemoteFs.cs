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
        Wrap(path, async () => (Stream)new GuardedStream(await client.OpenAsync(path, FileMode.Open, FileAccess.Read, ct), this, path));

    /// <summary>Exclusive create (SFTP O_EXCL): never over an existing file or a link planted at the name.</summary>
    public Task<Stream> CreateAsync(string path, CancellationToken ct) =>
        Wrap(path, async () => (Stream)new GuardedStream(await client.OpenAsync(path, FileMode.CreateNew, FileAccess.Write, ct), this, path));

    public Task UploadAsync(Stream source, string path, Action<long> progress, CancellationToken ct) => Wrap(path, async () =>
    {
        // canOverride false: exclusive create, so nothing at that name (a file, a planted link) is written through.
        await client.UploadFileAsync(source, path, false, new UploadProgress(progress), ct);
        return 0;
    });

    /// <summary>Reports straight away on the uploading thread (Progress&lt;T&gt; would post to a context).</summary>
    private sealed class UploadProgress(Action<long> progress) : IProgress<UploadFileProgressReport>
    {
        public void Report(UploadFileProgressReport value) => progress((long)value.TotalBytesUploaded);
    }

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
        catch (Exception e) when (Translate(e, path) is { } plain) { throw plain; }
    }

    /// <summary>SSH.NET's exceptions as Binder's: a lost connection, a missing item, or a plain message. Null = leave it.</summary>
    private Exception? Translate(Exception e, string path) => e switch
    {
        OperationCanceledException or RemoteException => null,
        SftpPathNotFoundException => new RemoteMissingException($"“{path}” isn't there.", e),
        SftpPermissionDeniedException => new RemoteException($"Permission denied: {path}", e),
        SshConnectionException or SocketException or ObjectDisposedException or SshOperationTimeoutException or IOException
            => new RemoteDroppedException($"The connection to {server} was lost.", e),
        InvalidOperationException when !client.IsConnected => new RemoteDroppedException($"The connection to {server} was lost.", e),
        SshException => new RemoteException($"{path}: {e.Message}", e),
        _ => null,
    };

    /// <summary>A transfer stream whose failures read like the rest (a dead connection is "lost", not an SSH.NET type).</summary>
    private sealed class GuardedStream(Stream inner, SftpRemoteFs owner, string path) : Stream
    {
        private T Run<T>(Func<T> f) { try { return f(); } catch (Exception e) when (owner.Translate(e, path) is { } plain) { throw plain; } }
        private async ValueTask<T> RunAsync<T>(Func<ValueTask<T>> f) { try { return await f(); } catch (Exception e) when (owner.Translate(e, path) is { } plain) { throw plain; } }
        public override bool CanRead => inner.CanRead;
        public override bool CanSeek => inner.CanSeek;
        public override bool CanWrite => inner.CanWrite;
        public override long Length => Run(() => inner.Length);
        public override long Position { get => inner.Position; set => inner.Position = value; }
        public override void Flush() => Run(() => { inner.Flush(); return 0; });
        public override Task FlushAsync(CancellationToken ct) => RunAsync(async () => { await inner.FlushAsync(ct); return 0; }).AsTask();
        public override int Read(byte[] buffer, int offset, int count) => Run(() => inner.Read(buffer, offset, count));
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default) => RunAsync(() => inner.ReadAsync(buffer, ct));
        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken ct) => ReadAsync(buffer.AsMemory(offset, count), ct).AsTask();
        public override void Write(byte[] buffer, int offset, int count) => Run(() => { inner.Write(buffer, offset, count); return 0; });
        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken ct = default) => new(RunAsync(async () => { await inner.WriteAsync(buffer, ct); return 0; }).AsTask());
        public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken ct) => WriteAsync(buffer.AsMemory(offset, count), ct).AsTask();
        public override long Seek(long offset, SeekOrigin origin) => Run(() => inner.Seek(offset, origin));
        public override void SetLength(long value) => Run(() => { inner.SetLength(value); return 0; });
        protected override void Dispose(bool disposing) { if (disposing) { try { inner.Dispose(); } catch (Exception) { /* closing on a dead connection */ } } base.Dispose(disposing); }
        public override async ValueTask DisposeAsync() { try { await inner.DisposeAsync(); } catch (Exception) { } await base.DisposeAsync(); }
    }

    public ValueTask DisposeAsync()
    {
        try { if (client.IsConnected) client.Disconnect(); }
        catch (Exception) { /* already gone */ }
        client.Dispose();
        return ValueTask.CompletedTask;
    }
}
