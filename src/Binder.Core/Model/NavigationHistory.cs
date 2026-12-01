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
}
