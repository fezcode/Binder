namespace Binder.Core.Model;

public static class Locations
{
    private static string Home => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    /// <summary>The closest folder at or above <paramref name="path"/> that still exists; home if the drive is gone.</summary>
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
    public static string? TryNormalize(string userInput)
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
        if (!Directory.Exists(s)) return null;
        return s.Length > 3 ? s.TrimEnd('\\') : s;
    }
}
