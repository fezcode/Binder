using Binder.Core.Remote;

namespace Binder.Remote;

/// <summary>
/// One signed-in connection per server, shared by browsing and operations, so a server that needs a password asks once
/// per connection rather than once per action. A connection closes after <c>idle</c> with no holds (no window showing
/// the server, no operation using it); a dropped connection reconnects once per call, then fails.
/// </summary>
public sealed class RemoteSessions(IRemoteConnector connector, Func<IRemotePrompts> prompts, TimeSpan idle, Func<Exception, bool>? isDrop = null) : IAsyncDisposable
{
    private readonly Func<Exception, bool> isDrop = isDrop ?? (e => e is RemoteDroppedException);
    private readonly IRemoteConnector connector = connector;
    private readonly Func<IRemotePrompts> prompts = prompts;
    private readonly TimeSpan idle = idle;
    private readonly Dictionary<string, Session> sessions = new(StringComparer.Ordinal);
    private readonly Lock gate = new();
    /// <summary>Set by <see cref="CloseAllAsync"/> (Servers turned off): nothing connects again.</summary>
    private volatile bool closed;

    /// <summary>The session key for a place: <c>user@host[:port]</c> with the effective user name.</summary>
    public static string KeyOf(RemoteLocation where, ServerEntry? saved) =>
        (where with { User = where.User ?? saved?.User ?? Environment.UserName }).Server;

    public Task<IRemoteFs> GetAsync(RemoteLocation where, ServerEntry? saved, CancellationToken ct)
    {
        Session s;
        lock (gate)
        {
            string key = KeyOf(where, saved);
            if (!sessions.TryGetValue(key, out s!)) sessions[key] = s = new Session(this, key, where, saved);
        }
        s.Remember(where, saved);
        return s.GetAsync(ct);
    }

    /// <summary>Keeps the server's connection open (a window shows it, an operation uses it) until disposed.</summary>
    public IDisposable Hold(string key)
    {
        Session s;
        lock (gate)
        {
            if (!sessions.TryGetValue(key, out s!)) sessions[key] = s = new Session(this, key, null, null);
        }
        return s.Hold();
    }

    public async Task DisconnectAsync(string key)
    {
        Session? s;
        lock (gate) s = sessions.GetValueOrDefault(key);
        if (s is not null) await s.CloseAsync();
    }

    public async Task CloseAllAsync()
    {
        closed = true;
        List<Session> all;
        lock (gate) all = [.. sessions.Values];
        foreach (var s in all) await s.CloseAsync();
    }

    public ValueTask DisposeAsync() => new(CloseAllAsync());

    private sealed class Session(RemoteSessions owner, string key, RemoteLocation? where, ServerEntry? saved)
    {
        private readonly Lock gate = new();
        private Task<IRemoteFs>? connecting;
        private CancellationTokenSource? connectCts;
        /// <summary>A reconnect failed: calls fail at once until someone opens the server again (GetAsync).</summary>
        private bool dead;
        private int holds;
        private DateTime lastUse = DateTime.UtcNow;
        private Timer? timer;
        private RemoteLocation? where = where;
        private ServerEntry? saved = saved;

        public async Task<IRemoteFs> GetAsync(CancellationToken ct)
        {
            var fs = await CurrentAsync(ct, fresh: true);
            return new SessionFs(this, fs.HomePath); // read now: later reads must never wait on a reconnect
        }

        public void Remember(RemoteLocation w, ServerEntry? s) { lock (gate) { where ??= w; saved ??= s; } }

        private string Lost => $"The connection to {key} was lost.";

        /// <summary>
        /// The live connection, opening it if needed. Concurrent callers share one sign-in, and the sign-in belongs to
        /// the session (a caller giving up mid-connect leaves it running for the others; only closing cancels it).
        /// </summary>
        public Task<IRemoteFs> CurrentAsync(CancellationToken ct, bool fresh = false)
        {
            lock (gate)
            {
                if (owner.closed) throw new RemoteException("Servers were turned off.");
                if (fresh) dead = false;
                else if (dead) throw new RemoteException(Lost);
                Touch();
                if (connecting is not { IsFaulted: false, IsCanceled: false })
                {
                    if (where is null) throw new RemoteException($"Binder doesn't know how to reach {key}.");
                    connectCts = new CancellationTokenSource();
                    connecting = owner.connector.OpenAsync(where, saved, owner.prompts(), connectCts.Token);
                }
                return connecting.WaitAsync(ct);
            }
        }

        /// <summary>Drops the connection that just failed (only if it is still the current one) and opens a new one.</summary>
        public async Task<IRemoteFs> ReconnectAsync(IRemoteFs failed, CancellationToken ct)
        {
            Task<IRemoteFs>? old = null;
            lock (gate)
            {
                if (connecting is { IsCompletedSuccessfully: true } c && ReferenceEquals(c.Result, failed)) { old = connecting; connecting = null; }
            }
            if (old is not null) await SafeDisposeAsync(old.Result);
            return await CurrentAsync(ct);
        }

        public async Task<T> UseAsync<T>(Func<IRemoteFs, Task<T>> action, CancellationToken ct)
        {
            var fs = await CurrentAsync(ct);
            try { return await action(fs); }
            catch (Exception e) when (owner.isDrop(e) && e is not OperationCanceledException)
            {
                try
                {
                    fs = await ReconnectAsync(fs, ct);
                    return await action(fs);
                }
                catch (Exception again) when (again is not OperationCanceledException && (owner.isDrop(again) || again is RemoteException))
                {
                    lock (gate) dead = true; // one reconnect per loss: the rest of an operation fails fast
                    throw new RemoteException(Lost, again);
                }
            }
            finally { lock (gate) Touch(); }
        }

        public IDisposable Hold()
        {
            lock (gate) { holds++; Touch(); }
            return new Release(this);
        }

        private sealed class Release(Session s) : IDisposable
        {
            private int done;
            public void Dispose()
            {
                if (Interlocked.Exchange(ref done, 1) == 1) return;
                lock (s.gate) { s.holds--; s.Touch(); }
            }
        }

        /// <summary>Records use and (re)arms the idle timer. Call under the lock.</summary>
        private void Touch()
        {
            lastUse = DateTime.UtcNow;
            timer ??= new Timer(_ => _ = IdleCheckAsync());
            timer.Change(owner.idle, Timeout.InfiniteTimeSpan);
        }

        private async Task IdleCheckAsync()
        {
            Task<IRemoteFs>? toClose = null;
            lock (gate)
            {
                if (holds > 0 || connecting is null) return;
                var left = owner.idle - (DateTime.UtcNow - lastUse);
                if (left > TimeSpan.Zero) { timer?.Change(left, Timeout.InfiniteTimeSpan); return; }
                toClose = connecting;
                connecting = null;
            }
            if (toClose is { IsCompletedSuccessfully: true }) await SafeDisposeAsync(toClose.Result);
        }

        public async Task CloseAsync()
        {
            Task<IRemoteFs>? toClose;
            lock (gate)
            {
                toClose = connecting;
                connecting = null;
                connectCts?.Cancel(); // a sign-in still running stops (and its prompts with it)
                connectCts = null;
            }
            if (toClose is not null)
            {
                try { await SafeDisposeAsync(await toClose); }
                catch (Exception) { /* it never connected */ }
            }
        }

        private static async Task SafeDisposeAsync(IRemoteFs fs)
        {
            try { await fs.DisposeAsync(); }
            catch (Exception) { /* closing a dead connection */ }
        }
    }

    /// <summary>What callers hold: every call goes to the live connection, reconnecting once if it dropped.</summary>
    private sealed class SessionFs(Session s, string home) : IRemoteFs
    {
        public string HomePath => home;
        public Task<IReadOnlyList<RemoteItem>> ListAsync(string path, CancellationToken ct) => s.UseAsync(fs => fs.ListAsync(path, ct), ct);
        public Task<RemoteItem?> StatAsync(string path, CancellationToken ct) => s.UseAsync(fs => fs.StatAsync(path, ct), ct);
        public Task<Stream> OpenReadAsync(string path, CancellationToken ct) => s.UseAsync(fs => fs.OpenReadAsync(path, ct), ct);
        public Task<Stream> CreateAsync(string path, CancellationToken ct) => s.UseAsync(fs => fs.CreateAsync(path, ct), ct);
        public Task UploadAsync(Stream source, string path, Action<long> progress, CancellationToken ct) => s.UseAsync(async fs => { await fs.UploadAsync(source, path, progress, ct); return 0; }, ct);
        public Task RenameAsync(string from, string to, CancellationToken ct) => s.UseAsync(async fs => { await fs.RenameAsync(from, to, ct); return 0; }, ct);
        public Task DeleteFileAsync(string path, CancellationToken ct) => s.UseAsync(async fs => { await fs.DeleteFileAsync(path, ct); return 0; }, ct);
        public Task DeleteFolderAsync(string path, CancellationToken ct) => s.UseAsync(async fs => { await fs.DeleteFolderAsync(path, ct); return 0; }, ct);
        public Task CreateFolderAsync(string path, CancellationToken ct) => s.UseAsync(async fs => { await fs.CreateFolderAsync(path, ct); return 0; }, ct);
        public Task SetModifiedAsync(string path, DateTime modifiedUtc, CancellationToken ct) => s.UseAsync(async fs => { await fs.SetModifiedAsync(path, modifiedUtc, ct); return 0; }, ct);
        /// <summary>The session owns the connection.</summary>
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
