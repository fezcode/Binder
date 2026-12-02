namespace Binder.Core.Operations;

/// <summary>Windows (Explorer) naming conventions for copies, kept-both items and new items, and rename checks.</summary>
public static class Names
{
    private static readonly HashSet<string> Reserved = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
    };

    private static (string Stem, string Ext) Split(string name)
    {
        string ext = Path.GetExtension(name);
        // ".gitignore" is all extension to .NET; treat it as a stem so copies read ".gitignore - Copy".
        if (ext.Length == name.Length) ext = "";
        return (name[..^ext.Length], ext);
    }

    /// <summary>"a - Copy.txt", then "a - Copy (2).txt", …</summary>
    public static string CopyName(string name, Func<string, bool> exists)
    {
        var (stem, ext) = Split(name);
        string first = $"{stem} - Copy{ext}";
        if (!exists(first)) return first;
        for (int n = 2; ; n++)
        {
            string candidate = $"{stem} - Copy ({n}){ext}";
            if (!exists(candidate)) return candidate;
        }
    }

    /// <summary>"a (2).txt", then "a (3).txt", … (the original name is taken).</summary>
    public static string KeepBothName(string name, Func<string, bool> exists)
    {
        var (stem, ext) = Split(name);
        for (int n = 2; ; n++)
        {
            string candidate = $"{stem} ({n}){ext}";
            if (!exists(candidate)) return candidate;
        }
    }

    /// <summary>"New folder", then "New folder (2)", … ; extension is appended ("New Text Document.txt").</summary>
    public static string NewItemName(string baseName, string extension, Func<string, bool> exists)
    {
        string first = baseName + extension;
        return exists(first) ? KeepBothName(first, exists) : first;
    }

    /// <summary>Null if <paramref name="newName"/> can be used in <paramref name="folder"/>, otherwise why not.</summary>
    public static string? Validate(string newName, string folder, string? currentName)
    {
        if (string.IsNullOrWhiteSpace(newName)) return "A name can't be empty.";
        if (newName.Length > 255) return "That name is too long.";
        if (newName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            return "A name can't contain any of these characters: \\ / : * ? \" < > |";
        if (newName.EndsWith('.') || newName.EndsWith(' ')) return "A name can't end with a dot or a space.";
        if (Reserved.Contains(Split(newName).Stem) || Reserved.Contains(newName))
            return $"“{newName}” is reserved by Windows.";
        bool sameItem = currentName is not null && string.Equals(newName, currentName, StringComparison.OrdinalIgnoreCase);
        if (!sameItem && Path.Exists(Path.Combine(folder, newName)))
            return $"There's already an item named “{newName}” here.";
        return null;
    }
}
