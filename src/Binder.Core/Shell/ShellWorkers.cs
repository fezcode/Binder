namespace Binder.Core.Shell;

/// <summary>
/// A few dedicated STA threads for shell calls (icons). Shell image APIs expect a single-threaded COM
/// apartment; one thread made per-file icons (.exe, .lnk) trickle in one by one, so several run in
/// parallel. Requests are served newest-first: the rows just scrolled into view are the ones the user
/// is looking at. Callers await instead of blocking a thread-pool thread.
/// </summary>
public sealed class ShellWorkers : IDisposable
{
    private readonly Stack<Action> work = new();
    private readonly SemaphoreSlim available = new(0);
    private readonly CancellationTokenSource stop = new();
    private readonly Thread[] threads;

    public ShellWorkers(int count)
    {
        threads = new Thread[count];
        for (int i = 0; i < count; i++)
        {
            threads[i] = new Thread(Loop) { IsBackground = true, Name = $"Binder shell worker {i + 1}" };
            threads[i].SetApartmentState(ApartmentState.STA);
            threads[i].Start();
        }
    }

    public Task<T> RunAsync<T>(Func<T> func)
    {
        var done = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (work) work.Push(() =>
        {
            try { done.SetResult(func()); }
            catch (Exception e) { done.SetException(e); }
        });
        available.Release();
        return done.Task;
    }

    private void Loop()
    {
        try
        {
            while (true)
            {
                available.Wait(stop.Token);
                Action job;
                lock (work) job = work.Pop();
                job();
            }
        }
        catch (OperationCanceledException) { }
    }

    public void Dispose() => stop.Cancel();
}
