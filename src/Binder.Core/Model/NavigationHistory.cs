namespace Binder.Core.Model;

/// <summary>Back/forward history of visited folders.</summary>
public sealed class NavigationHistory
{
    private readonly List<string> stack = [];
    private int index = -1;

    public string? Current => index >= 0 ? stack[index] : null;
    public bool CanGoBack => index > 0;
    public bool CanGoForward => index >= 0 && index < stack.Count - 1;

    public void Navigate(string path)
    {
        if (Current is { } c && string.Equals(c, path, StringComparison.OrdinalIgnoreCase)) return;
        stack.RemoveRange(index + 1, stack.Count - index - 1);
        stack.Add(path);
        index = stack.Count - 1;
    }

    public string GoBack()
    {
        if (!CanGoBack) throw new InvalidOperationException("Nothing to go back to.");
        return stack[--index];
    }

    public string GoForward()
    {
        if (!CanGoForward) throw new InvalidOperationException("Nothing to go forward to.");
        return stack[++index];
    }

    /// <summary>Places Back would visit, the nearest first (for the Back button's menu).</summary>
    public IReadOnlyList<string> BackList => index <= 0 ? [] : stack.Take(index).Reverse().ToList();

    /// <summary>Places Forward would visit, the nearest first.</summary>
    public IReadOnlyList<string> ForwardList => index < 0 ? [] : stack.Skip(index + 1).ToList();

    /// <summary>Moves <paramref name="steps"/> back (negative) or forward (positive) at once; the rest stays.</summary>
    public string Jump(int steps)
    {
        int target = index + steps;
        if (index < 0 || target < 0 || target >= stack.Count) throw new ArgumentOutOfRangeException(nameof(steps));
        index = target;
        return stack[index];
    }
}
