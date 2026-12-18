using Binder.Core.Remote;
using Binder.Remote;

namespace Binder.Core.Tests.Remote;

public class RemoteSessionsTests
{
    private sealed class NoPrompts : IRemotePrompts
    {
        public Task<bool> TrustNewHostAsync(string host, int port, string keyType, string fingerprint) => Task.FromResult(false);
        public Task HostChangedAsync(string host, int port, string keyType, string fingerprint) => Task.CompletedTask;
        public Task<string?> AskSecretAsync(string server, string prompt, bool echo) => Task.FromResult<string?>(null);
    }

    /// <summary>Counts sign-ins; each connection is a FakeRemoteFs that can be made to "drop".</summary>
    private sealed class Connector(Func<int, FakeRemoteFs>? make = null) : IRemoteConnector
    {
        public int Opens;
        public List<FakeRemoteFs> Made { get; } = [];
        public TaskCompletionSource? Gate;
        public async Task<IRemoteFs> OpenAsync(RemoteLocation where, ServerEntry? saved, IRemotePrompts prompts, CancellationToken ct)
        {
            int n = Interlocked.Increment(ref Opens);
            if (Gate is not null) await Gate.Task;
            var fs = make?.Invoke(n) ?? new FakeRemoteFs().File("/x", 1);
            Made.Add(fs);
            return fs;
        }
    }

    private static readonly RemoteLocation Where = RemoteLocation.Parse("sftp://me@h/x")!;

    [Fact]
    public async Task SameServer_SharesOneConnection()
    {
        var c = new Connector();
        await using var s = new RemoteSessions(c, () => new NoPrompts(), TimeSpan.FromMinutes(10));
        var a = await s.GetAsync(Where, null, default);
        var b = await s.GetAsync(RemoteLocation.Parse("sftp://me@H/other")!, null, default);
        await a.ListAsync("/", default);
        await b.ListAsync("/", default);
        Assert.Equal(1, c.Opens);
        await s.GetAsync(RemoteLocation.Parse("sftp://you@h/")!, null, default);
        Assert.Equal(2, c.Opens);
    }

    [Fact]
    public async Task ConcurrentFirstUse_SignsInOnce()
    {
        var c = new Connector { Gate = new TaskCompletionSource() };
        await using var s = new RemoteSessions(c, () => new NoPrompts(), TimeSpan.FromMinutes(10));
        var first = s.GetAsync(Where, null, default);
        var second = s.GetAsync(Where, null, default);
        c.Gate.SetResult();
        await Task.WhenAll(first, second);
        Assert.Equal(1, c.Opens);
    }

    [Fact]
    public async Task Idle_ClosesAfterTimeout_OnlyWithoutHolds()
    {
        var c = new Connector();
        await using var s = new RemoteSessions(c, () => new NoPrompts(), TimeSpan.FromMilliseconds(150));
        using (s.Hold(Where.Server))
        {
            await s.GetAsync(Where, null, default);
            await Task.Delay(400);
            Assert.False(c.Made[0].Disposed);
        }
        await Task.Delay(600);
        Assert.True(c.Made[0].Disposed);
        await s.GetAsync(Where, null, default);
        Assert.Equal(2, c.Opens);
    }

    [Fact]
    public async Task Session_DropsOnce_ReconnectsThenFails()
    {
        // Every connection "drops" (its listing fails as a lost connection).
        var c = new Connector(_ => new FakeRemoteFs().FailOn("/"));
        await using var s = new RemoteSessions(c, () => new NoPrompts(), TimeSpan.FromMinutes(10), isDrop: e => e is RemoteException);
        var fs = await s.GetAsync(Where, null, default);
        var e = await Assert.ThrowsAsync<RemoteException>(() => fs.ListAsync("/", default));
        Assert.Equal(2, c.Opens);
        Assert.Contains("was lost", e.Message);

        // A connection that comes back works on the retry.
        var c2 = new Connector(n => n == 1 ? new FakeRemoteFs().FailOn("/") : new FakeRemoteFs().File("/x", 1));
        await using var s2 = new RemoteSessions(c2, () => new NoPrompts(), TimeSpan.FromMinutes(10), isDrop: e => e is RemoteException);
        var fs2 = await s2.GetAsync(Where, null, default);
        Assert.Single(await fs2.ListAsync("/", default));
        Assert.Equal(2, c2.Opens);
    }

    [Fact]
    public async Task Disconnect_ClosesThatServer()
    {
        var c = new Connector();
        await using var s = new RemoteSessions(c, () => new NoPrompts(), TimeSpan.FromMinutes(10));
        await s.GetAsync(Where, null, default);
        await s.DisconnectAsync(Where.Server);
        Assert.True(c.Made[0].Disposed);
        await s.CloseAllAsync();
    }

    [Fact]
    public async Task AfterCloseAll_NothingReconnects()
    {
        // Turning Servers off: a transfer unwinding afterwards (removing its part file) must not sign in again.
        var c = new Connector();
        var s = new RemoteSessions(c, () => new NoPrompts(), TimeSpan.FromMinutes(10));
        var fs = await s.GetAsync(Where, null, default);
        await s.CloseAllAsync();
        await Assert.ThrowsAnyAsync<RemoteException>(() => fs.DeleteFileAsync("/x", CancellationToken.None));
        Assert.Equal(1, c.Opens);
    }

    [Fact]
    public async Task ACallerCancellingMidConnect_DoesNotSpoilTheConnectionForOthers()
    {
        var c = new Connector { Gate = new TaskCompletionSource() };
        await using var s = new RemoteSessions(c, () => new NoPrompts(), TimeSpan.FromMinutes(10));
        using var leaving = new CancellationTokenSource();
        var first = s.GetAsync(Where, null, leaving.Token);
        var second = s.GetAsync(Where, null, default);
        leaving.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first);
        c.Gate.SetResult();
        await second;
        await s.GetAsync(Where, null, default);
        Assert.Equal(1, c.Opens);
    }

    [Fact]
    public async Task AServerThatStaysGone_IsReconnectedOnce_NotForEveryItem()
    {
        var c = new Connector(n => n == 1 ? new FakeRemoteFs().FailOn("/a").FailOn("/b") : throw new RemoteException("Couldn't reach h:22"));
        await using var s = new RemoteSessions(c, () => new NoPrompts(), TimeSpan.FromMinutes(10), isDrop: e => e is RemoteException);
        var fs = await s.GetAsync(Where, null, default);
        await Assert.ThrowsAnyAsync<RemoteException>(() => fs.ListAsync("/a", default));
        await Assert.ThrowsAnyAsync<RemoteException>(() => fs.ListAsync("/b", default));
        await Assert.ThrowsAnyAsync<RemoteException>(() => fs.ListAsync("/b", default));
        Assert.Equal(2, c.Opens);
        // A new request (opening the folder again) tries afresh.
        await Assert.ThrowsAnyAsync<RemoteException>(() => s.GetAsync(Where, null, default));
        Assert.Equal(3, c.Opens);
    }

    [Fact] // #1
    public async Task HomePath_NeverConnects()
    {
        // Read on the UI thread right after GetAsync: it must not wait on a (re)connect, whose prompts need that thread.
        var c = new Connector(_ => new FakeRemoteFs { HomePath = "/home/me" });
        await using var s = new RemoteSessions(c, () => new NoPrompts(), TimeSpan.FromMinutes(10));
        var fs = await s.GetAsync(Where, null, default);
        await s.DisconnectAsync(Where.Server);
        Assert.Equal("/home/me", fs.HomePath);
        Assert.Equal(1, c.Opens);
    }
}
