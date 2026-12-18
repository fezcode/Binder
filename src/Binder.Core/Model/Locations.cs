namespace Binder.Core.Model;

public static class Locations
{
    private static string Home => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    /// <summary>The closest folder at or above <paramref name="path"/> that still exists; home if the drive is gone.</summary>
    /// <summary>
    /// The child of <paramref name="arrived"/> that leads to <paramref name="left"/> (spelled as in
    /// <paramref name="left"/>), or null when <paramref name="left"/> isn't inside it. Going Back or Up selects the
    /// folder you came from, as Finder does.
    /// </summary>
    public static string? ChildToward(string arrived, string? left)
    {
        if (left is null || arrived.StartsWith("binder:", StringComparison.OrdinalIgnoreCase)) return null;
        if (Remote.RemoteLocation.Parse(arrived) is { } here)
        {
            if (Remote.RemoteLocation.Parse(left) is not { } from || from.Server != here.Server) return null;
            string prefix = here.Path == "/" ? "/" : here.Path + "/";
            if (!from.Path.StartsWith(prefix, StringComparison.Ordinal) || from.Path.Length <= prefix.Length) return null;
            return here.Child(from.Path[prefix.Length..].Split('/')[0]).Format();
        }
        string parent = arrived.TrimEnd('\\') + "\\";
        if (left.Length <= parent.Length || !left.StartsWith(parent, StringComparison.OrdinalIgnoreCase)) return null;
        int end = left.IndexOf('\\', parent.Length);
        return end < 0 ? left.TrimEnd('\\') : left[..end];
    }

    public static string NearestExisting(string path)
    {
        string? p = path;
        while (!string.IsNullOrEmpty(p))
        {
            if (Directory.Exists(p)) return p;
            p = Path.GetDirectoryName(p);
        }
        return Home;
    }

    /// <summary>Turns typed text ("%TEMP%", "\"C:\\Windows\"", "C:") into an existing full folder path, or null.</summary>
    /// <summary>The folder above a folder or server folder; null at a drive or server root.</summary>
    public static string? ParentOf(string location) =>
        Remote.RemoteLocation.Parse(location) is { } remote ? remote.Parent?.Format() : Path.GetDirectoryName(location.TrimEnd('\\'));

    public static string? TryNormalize(string userInput) =>
        FullPath(userInput) is { } s && Directory.Exists(s) ? s : null;

    /// <summary>
    /// Where typed text leads: an existing folder (nothing to select), a ZIP (opened like a folder), or a file, which
    /// leads to the folder holding it with the file selected. Null when nothing is there.
    /// </summary>
    public static (string Folder, string? Select)? TryLocate(string userInput)
    {
        if (FullPath(userInput) is not { } s) return null;
        if (Directory.Exists(s)) return (s, null);
        if (!File.Exists(s)) return null;
        if (s.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)) return (s, null);
        return Path.GetDirectoryName(s) is { } folder ? (folder, s) : null;
    }

    private static string? FullPath(string userInput)
    {
        string s = userInput.Trim().Trim('"').Trim();
        if (s.Length == 0) return null;
        s = Environment.ExpandEnvironmentVariables(s);
        if (s.Length == 2 && s[1] == ':') s += "\\";
        if (!Path.IsPathFullyQualified(s)) return null;
        try
        {
            s = Path.GetFullPath(s);
        }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return null;
        }
        return s.Length > 3 ? s.TrimEnd('\\') : s;
    }
}
