using System.Runtime.CompilerServices;
using Binder.Core.Model;
using Binder.Core.Remote;
using Binder.Core.Shell;
using Binder.Remote;

namespace Binder;

/// <summary>
/// The app's only way into Binder.Remote (and so SSH.NET). Every member that touches a Binder.Remote type is
/// <see cref="MethodImplOptions.NoInlining"/> and the sessions are kept as <see cref="object"/>, so .NET loads neither
/// assembly until one of those members runs, and they run only while Servers are on.
/// </summary>
internal static class RemoteGate
{
    public static bool On => App.Settings.ServersEnabled;

    private static object? sessions;
    private static readonly KindProvider Kinds = new();

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static RemoteSessions Sessions()
    {
        if (!On) throw new RemoteException("Servers are turned off. Turn them on in Settings > Servers.");
        return (RemoteSessions)(sessions ??= new RemoteSessions(
            new SftpConnector(new KnownHosts(KnownHosts.DefaultFile), agent: new SshAgent(), config: host => SshConfig.Load(SshConfig.DefaultFile).Resolve(host)),
            () => new RemotePrompts(App.Current.ActiveWindow), TimeSpan.FromMinutes(10)));
    }

    /// <summary>The shared connection to the server <paramref name="where"/> is on (signing in if needed, off the UI thread).</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static Task<IRemoteFs> OpenAsync(RemoteLocation where, CancellationToken ct)
    {
        var s = Sessions();
        var saved = App.Settings.FindServer(where);
        return Task.Run(() => s.GetAsync(where, saved, ct), ct);
    }

    /// <summary>Keeps the server's connection open while a window shows it or an operation uses it.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static IDisposable Hold(RemoteLocation where) =>
        On ? Sessions().Hold(RemoteSessions.KeyOf(where, App.Settings.FindServer(where))) : new Nothing();

    /// <summary>Nothing to do (and nothing loaded) when no connection was ever made.</summary>
    public static Task DisconnectAsync(RemoteLocation where) => sessions is null ? Task.CompletedTask : DisconnectCore(where);

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Task DisconnectCore(RemoteLocation where) =>
        sessions is RemoteSessions s ? s.DisconnectAsync(RemoteSessions.KeyOf(where, App.Settings.FindServer(where))) : Task.CompletedTask;

    /// <summary>Closes every connection and forgets the sessions (Servers turned off).</summary>
    public static Task TurnOffAsync()
    {
        var stop = stopAll;
        stopAll = new CancellationTokenSource();
        stop.Cancel(); // running transfers stop (their part files are removed as they unwind)
        return sessions is null ? Task.CompletedTask : CloseSessionsAsync();
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async Task CloseSessionsAsync()
    {
        if (sessions is not RemoteSessions s) return;
        sessions = null;
        await s.CloseAllAsync();
    }

    /// <summary>A server folder for the list. Failures (and a cancelled sign-in) become the folder's message.</summary>
    public static async Task<ReadResult> ReadAsync(RemoteLocation where, bool showHidden, CancellationToken ct)
    {
        if (!On) return ReadResult.Failed("Servers are turned off. Turn them on in Settings > Servers.");
        try
        {
            var fs = await OpenAsync(where, ct);
            return await RemoteReader.ReadAsync(fs, where, showHidden, Kinds, ct);
        }
        catch (RemoteException e) { return ReadResult.Failed(e.Message); }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return ReadResult.Failed("Signing in was cancelled."); }
    }

    /// <summary>The folder a saved server's sidebar entry opens: its start folder, else the login folder.</summary>
    public static async Task<string?> StartFolderAsync(ServerEntry server, CancellationToken ct)
    {
        string path = Binder.Core.Sidebar.SidebarModel.ServerPath(server);
        if (server.StartPath is { Length: > 0 } || RemoteLocation.Parse(path) is not { } root) return path;
        var fs = await OpenAsync(root, ct);
        return (root with { Path = "/" }).Format().TrimEnd('/') + (fs.HomePath.StartsWith('/') ? fs.HomePath : "/" + fs.HomePath);
    }

    /// <summary>Signs in with a server's settings as typed (not saved yet) and returns its login folder; then disconnects.
    /// Uses its own connection, never the shared ones.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static async Task<string> TestAsync(ServerEntry server, IRemotePrompts prompts, CancellationToken ct)
    {
        var connector = new SftpConnector(new KnownHosts(KnownHosts.DefaultFile), agent: new SshAgent(), config: host => SshConfig.Load(SshConfig.DefaultFile).Resolve(host));
        var fs = await Task.Run(() => connector.OpenAsync(Binder.Core.Settings.BinderSettings.RootOf(server), server, prompts, ct), ct);
        await using (fs) return fs.HomePath;
    }

    private static CancellationTokenSource stopAll = new();
    private static int running;

    /// <summary>Remote operations running now (turning Servers off asks first while any are).</summary>
    public static bool Busy => Volatile.Read(ref running) > 0;

    /// <summary>For a remote operation: a token that also stops when Servers are turned off; dispose when it ends.</summary>
    public static (IDisposable Scope, CancellationToken Token) BeginOperation(CancellationToken ct)
    {
        Interlocked.Increment(ref running);
        var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, stopAll.Token);
        return (new Ended(linked), linked.Token);
    }

    private sealed class Ended(CancellationTokenSource linked) : IDisposable
    {
        private int done;
        public void Dispose()
        {
            if (Interlocked.Exchange(ref done, 1) == 1) return;
            Interlocked.Decrement(ref running);
            linked.Dispose();
        }
    }

    /// <summary>Search inside a server folder (see <see cref="RemoteSearch"/>).</summary>
    public static async IAsyncEnumerable<Binder.Core.Places.SearchBatch> SearchAsync(RemoteLocation folder, Binder.Core.Places.SearchQuery query, bool showHidden,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
    {
        var fs = await OpenAsync(folder, ct);
        await foreach (var batch in RemoteSearch.RunAsync(fs, folder, query, showHidden, Kinds, RemoteSearch.DefaultMaxFolders, ct))
            yield return batch;
    }

    /// <summary>
    /// A local copy of a server file for a preview or a thumbnail, without an operation row: in <paramref name="cacheKey"/>'s
    /// folder under the temporary root (reused when it is already there), else a fresh folder. Null when it couldn't be fetched.
    /// </summary>
    public static async Task<string?> FetchCopyAsync(string remoteFile, string? cacheKey, CancellationToken ct)
    {
        if (!On || RemoteLocation.Parse(remoteFile) is not { } where) return null;
        string folder = Path.Combine(RemoteTemp.Root, cacheKey is null ? Path.GetRandomFileName().Replace(".", "")[..8]
            : "thumbs-" + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(cacheKey)))[..16]);
        string expected = Path.Combine(folder, where.Name);
        if (cacheKey is not null && File.Exists(expected)) return expected;
        Directory.CreateDirectory(folder);
        try
        {
            using var hold = Hold(where);
            var result = await RemoteTransfer.RunAsync(Binder.Core.Operations.TransferKind.Copy, [remoteFile], folder, OpenAsync, new NeverAsked(), null, ct);
            return result.Result.Done is [var done] ? done.To : null;
        }
        catch (Exception e) when (e is RemoteException or IOException or UnauthorizedAccessException) { return null; }
    }

    private sealed class NeverAsked : Binder.Core.Operations.IClashResolver
    {
        public Task<(Binder.Core.Operations.Resolution Choice, bool ApplyToAll)> ResolveAsync(Binder.Core.Operations.Clash clash, CancellationToken ct) =>
            Task.FromResult((Binder.Core.Operations.Resolution.Skip, true));
    }

    /// <summary>Saved servers, then hosts named in ~/.ssh/config that aren't saved (opened by their alias).</summary>
    public static IReadOnlyList<ServerEntry> AllServers()
    {
        var saved = App.Settings.Servers.ToList();
        var fromConfig = SshConfig.Load(SshConfig.DefaultFile).Aliases
            .Where(a => !saved.Any(s => string.Equals(s.Host, a, StringComparison.OrdinalIgnoreCase) || string.Equals(s.Name, a, StringComparison.OrdinalIgnoreCase)))
            .Select(a => new ServerEntry(a, a));
        return [.. saved, .. fromConfig];
    }

    private sealed class Nothing : IDisposable { public void Dispose() { } }
}
