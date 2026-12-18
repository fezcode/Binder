namespace Binder.Core.Remote;

/// <summary>One entry of a server folder listing, as the server described it (names are checked by the caller).</summary>
public sealed record RemoteItem(string Name, bool IsFolder, bool IsLink, long Size, DateTime Modified);

/// <summary>What Binder shows the user when something on a server fails; the message is plain text for a person.</summary>
public class RemoteException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>The connection itself was lost (the session reconnects once on this).</summary>
public sealed class RemoteDroppedException(string message, Exception? inner = null) : RemoteException(message, inner);

/// <summary>The file or folder isn't there (a folder read then shows "not found", not an error).</summary>
public sealed class RemoteMissingException(string message, Exception? inner = null) : RemoteException(message, inner);

/// <summary>
/// A signed-in SFTP connection's file operations. Paths are absolute POSIX paths Binder built itself
/// (<see cref="RemoteLocation"/>); implementations never run shell commands.
/// </summary>
public interface IRemoteFs : IAsyncDisposable
{
    /// <summary>The login folder.</summary>
    string HomePath { get; }
    /// <summary>The folder's entries, never "." or "..". Missing folder: <see cref="RemoteMissingException"/>.</summary>
    Task<IReadOnlyList<RemoteItem>> ListAsync(string path, CancellationToken ct);
    /// <summary>Null when missing; follows links.</summary>
    Task<RemoteItem?> StatAsync(string path, CancellationToken ct);
    Task<Stream> OpenReadAsync(string path, CancellationToken ct);
    /// <summary>Creates a new file; fails when anything (a file, a link) is already there.</summary>
    Task<Stream> CreateAsync(string path, CancellationToken ct);
    /// <summary>
    /// Writes <paramref name="source"/> to a new file (exclusive create, like <see cref="CreateAsync"/>) with requests kept
    /// in flight, much faster than writing a stream. <paramref name="progress"/> gets the bytes sent so far.
    /// </summary>
    Task UploadAsync(Stream source, string path, Action<long> progress, CancellationToken ct);
    /// <summary>Fails when <paramref name="to"/> exists.</summary>
    Task RenameAsync(string from, string to, CancellationToken ct);
    /// <summary>A file, or a link itself (never what it points to).</summary>
    Task DeleteFileAsync(string path, CancellationToken ct);
    /// <summary>An empty folder only.</summary>
    Task DeleteFolderAsync(string path, CancellationToken ct);
    Task CreateFolderAsync(string path, CancellationToken ct);
    Task SetModifiedAsync(string path, DateTime modifiedUtc, CancellationToken ct);
}

/// <summary>Questions a connection asks the user; shown by the app. Answers are never stored.</summary>
public interface IRemotePrompts
{
    /// <summary>First contact with a host: true = trust it (the key is then added to known_hosts).</summary>
    Task<bool> TrustNewHostAsync(string host, int port, string keyType, string fingerprint);
    /// <summary>The host's key differs from known_hosts: the connection is refused; this tells the user why.</summary>
    Task HostChangedAsync(string host, int port, string keyType, string fingerprint);
    /// <summary>A password, passphrase or sign-in question; null = cancelled.</summary>
    Task<string?> AskSecretAsync(string server, string prompt, bool echo);
}

/// <summary>Opens signed-in connections (implemented in Binder.Remote).</summary>
public interface IRemoteConnector
{
    Task<IRemoteFs> OpenAsync(RemoteLocation where, ServerEntry? saved, IRemotePrompts prompts, CancellationToken ct);
}
