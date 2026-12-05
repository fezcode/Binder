namespace Binder.Core.Operations;

/// <summary>Finder-style names for new items: "Untitled", "Untitled 2", …</summary>
public static class ItemNames
{
    /// <summary>Finder's name for the folder made by "New Folder with Selection".</summary>
    public const string NewFolderWithItems = "New Folder With Items";

    /// <summary>
    /// <paramref name="preferred"/> if no item of that name is in <paramref name="folder"/>, otherwise "preferred 2",
    /// "preferred 3", … Files keep their extension ("a.txt" → "a 2.txt"). <paramref name="exists"/> gets full paths.
    /// </summary>
    public static string UniqueChildName(string folder, string preferred, Func<string, bool> exists, bool isFolder = true)
    {
        if (!exists(Path.Combine(folder, preferred))) return preferred;
        string ext = isFolder ? "" : Path.GetExtension(preferred);
        if (ext.Length == preferred.Length) ext = ""; // ".gitignore"
        string stem = preferred[..^ext.Length];
        for (int n = 2; ; n++)
        {
            string candidate = $"{stem} {n}{ext}";
            if (!exists(Path.Combine(folder, candidate))) return candidate;
        }
    }
}
