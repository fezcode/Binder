using Binder.Core.Shell;

namespace Binder.Core.Tests;

public class ShellWorkersTests
{
    [Fact]
    public async Task Workers_RunJobsConcurrently()
    {
        using var workers = new ShellWorkers(4);
        using var barrier = new Barrier(4);
        // Each job waits until all four are running at once: only possible with four parallel workers.
        var jobs = Enumerable.Range(0, 4).Select(_ => workers.RunAsync(() => barrier.SignalAndWait(TimeSpan.FromSeconds(5)))).ToList();
        var all = await Task.WhenAll(jobs);
        Assert.DoesNotContain(false, all);
    }

    [Fact]
    public async Task Workers_AreSta()
    {
        using var workers = new ShellWorkers(2);
        Assert.Equal(ApartmentState.STA, await workers.RunAsync(() => Thread.CurrentThread.GetApartmentState()));
    }

    [Fact]
    public async Task Workers_RunNewestRequestFirst()
    {
        using var workers = new ShellWorkers(1);
        using var gate = new ManualResetEventSlim();
        var order = new List<int>();
        var blocker = workers.RunAsync(() => { gate.Wait(); return 0; }); // occupies the only worker
        await Task.Delay(100);
        var queued = Enumerable.Range(1, 3).Select(i => workers.RunAsync(() => { lock (order) order.Add(i); return i; })).ToList();
        gate.Set();
        await Task.WhenAll(queued.Append(blocker));
        Assert.Equal([3, 2, 1], order); // rows just scrolled into view (latest requests) load first
    }

    [Fact]
    public async Task Workers_PropagateExceptions()
    {
        using var workers = new ShellWorkers(1);
        await Assert.ThrowsAsync<InvalidOperationException>(() => workers.RunAsync<int>(() => throw new InvalidOperationException()));
    }

    [Fact]
    public async Task IconProvider_GetAsync_ReturnsVisibleIcon()
    {
        using var t = new TempTree();
        var icon = await new IconProvider().GetAsync(t.File("a.txt"), false, 16);
        Assert.True(Enumerable.Range(0, 256).Any(i => icon.Bgra[i * 4 + 3] != 0));
    }
}
