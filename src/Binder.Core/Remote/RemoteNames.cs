namespace Binder.Core.Remote;

/// <summary>
/// Binder's own checks on names a server sends, independent of the SSH library: a server must never be able to make
/// Binder build a remote path it didn't choose or write outside the local destination the user picked.
/// </summary>
public static class RemoteNames
{
    private static readonly char[] WindowsForbidden = ['<', '>', ':', '"', '/', '\\', '|', '?', '*'];
    private static readonly HashSet<string> Reserved = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
        "COM\u00B9", "COM\u00B2", "COM\u00B3", "LPT\u00B9", "LPT\u00B2", "LPT\u00B3", "CONIN$", "CONOUT$",
    };

    /// <summary>A usable remote name: not empty, not "." or "..", no "/" and no NUL.</summary>
    public static bool IsValid(string name) => RemoteLocation.ValidName(name);

    /// <summary>Null when <paramref name="name"/> works as a Windows file name, else why it doesn't.</summary>
    public static string? WindowsProblem(string name)
    {
        if (name.Length == 0) return "has no name";
        if (name.Any(char.IsControl)) return "has a control character";
        if (name.IndexOfAny(WindowsForbidden) is int i and >= 0) return $"has a character Windows can't use ({name[i]})";
        if (name[^1] is '.' or ' ') return "ends with a dot or space";
        string stem = name.Split('.')[0].TrimEnd(' ');
        if (Reserved.Contains(stem)) return $"is a name Windows reserves ({stem.ToUpperInvariant()})";
        return null;
    }

    /// <summary>
    /// The local path for <paramref name="name"/> inside <paramref name="destinationFolder"/>, or null when the name isn't
    /// valid, can't exist on Windows, or would land anywhere but directly inside the destination.
    /// </summary>
    public static string? LocalTarget(string destinationFolder, string name)
    {
        if (!IsValid(name) || WindowsProblem(name) is not null) return null;
        string dest = Path.GetFullPath(destinationFolder);
        string target = Path.GetFullPath(Path.Combine(dest, name));
        string? parent = Path.GetDirectoryName(target);
        return parent is not null && string.Equals(parent.TrimEnd('\\'), dest.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase) ? target : null;
    }
}
