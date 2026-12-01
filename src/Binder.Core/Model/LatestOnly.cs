namespace Binder.Core.Model;

/// <summary>Makes sure only the newest request's result is used; starting a new one cancels the previous.</summary>
public sealed class LatestOnly
{
    private CancellationTokenSource? current;

    public CancellationToken Begin()
    {
        var next = new CancellationTokenSource();
        var previous = Interlocked.Exchange(ref current, next);
        previous?.Cancel();
        previous?.Dispose();
        return next.Token;
    }

    public bool IsCurrent(CancellationToken token)
    {
        var c = Volatile.Read(ref current);
        return c is not null && !token.IsCancellationRequested && c.Token == token;
    }
}
