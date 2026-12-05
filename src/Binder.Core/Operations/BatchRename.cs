namespace Binder.Core.Operations;

/// <summary>How "Rename N items" changes each name. Files are changed without their extension; folders as a whole.</summary>
public abstract record RenameRule;

/// <summary>Replace every occurrence of <paramref name="Find"/>. An empty Find changes nothing.</summary>
public sealed record ReplaceText(string Find, string Replace, bool MatchCase) : RenameRule;

/// <summary>Add <paramref name="Text"/> before the name, or after it (before the extension).</summary>
public sealed record AddText(string Text, bool AtEnd) : RenameRule;

/// <summary>"BaseName 1", "BaseName 2", … (or "1 BaseName"), zero-padded to the widest number, keeping extensions.</summary>
public sealed record Format(string BaseName, int StartAt, bool NumberAfter) : RenameRule;

/// <param name="Problem">Why the item can't take its new name (then NewName == OldName), or null.</param>
public sealed record RenamePlanItem(string Path, string OldName, string NewName, string? Problem);

/// <summary>Finder's "Rename N items": works out every new name up front so the whole batch can be checked before anything runs.</summary>
public static partial class BatchRename
{
    private static readonly HashSet<string> Reserved = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
    };

    private static readonly StringComparer PathComparer = StringComparer.OrdinalIgnoreCase;

    /// <summary>
    /// Plans the new name of every path, in the given order. Unchanged names come back with NewName == OldName and no
    /// Problem (skip them). Items with a Problem keep their old name. The planned names are unique within each folder,
    /// but renaming them one after another can still need a temporary name when one item takes another's old name.
    /// </summary>
    public static IReadOnlyList<RenamePlanItem> Plan(IReadOnlyList<string> paths, RenameRule rule,
        Func<string, bool> exists, Func<string, bool> isFolder)
    {
        int width = rule is Format f ? Math.Max(f.StartAt, f.StartAt + paths.Count - 1).ToString().Length : 0;
        var renamed = new HashSet<string>(paths.Select(Normalize), PathComparer);

        var items = new RenamePlanItem[paths.Count];
        var folders = new string[paths.Count];
        for (int i = 0; i < paths.Count; i++)
        {
            string path = Normalize(paths[i]);
            string folder = System.IO.Path.GetDirectoryName(path) ?? "";
            string oldName = System.IO.Path.GetFileName(path);
            folders[i] = folder;

            var (stem, ext) = Split(oldName, isFolder(paths[i]));
            string newStem = Apply(rule, stem, i, width);
            string newName = newStem + ext;
            string? problem = null;
            if (!string.Equals(newName, oldName, StringComparison.Ordinal))
            {
                // An emptied stem would leave just the extension (".txt"): treat that as an empty name.
                problem = string.IsNullOrWhiteSpace(newStem) ? "A name can't be empty." : Check(newName);
                bool sameItem = string.Equals(newName, oldName, StringComparison.OrdinalIgnoreCase);
                if (problem is null && !sameItem)
                {
                    string target = System.IO.Path.Combine(folder, newName);
                    if (exists(target) && !renamed.Contains(target))
                        problem = $"There's already an item named “{newName}” here.";
                }
            }
            items[i] = problem is null
                ? new RenamePlanItem(paths[i], oldName, newName, null)
                : new RenamePlanItem(paths[i], oldName, oldName, problem);
        }

        // Duplicates among the planned names. Reverting one item to its old name can make it clash with another, so repeat.
        for (bool changed = true; changed;)
        {
            changed = false;
            var clashes = Enumerable.Range(0, items.Length)
                .GroupBy(i => System.IO.Path.Combine(folders[i], items[i].NewName), PathComparer)
                .Where(g => g.Count() > 1);
            foreach (var group in clashes)
                foreach (int i in group)
                {
                    var item = items[i];
                    if (item.Problem is not null || string.Equals(item.NewName, item.OldName, StringComparison.Ordinal)) continue;
                    items[i] = item with { NewName = item.OldName, Problem = $"Another item would also be named “{item.NewName}”." };
                    changed = true;
                }
        }
        return items;
    }

    private static string Apply(RenameRule rule, string stem, int index, int width) => rule switch
    {
        ReplaceText r when r.Find.Length == 0 => stem,
        ReplaceText r => stem.Replace(r.Find, r.Replace ?? "", r.MatchCase ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase),
        AddText a => a.AtEnd ? stem + a.Text : a.Text + stem,
        Format f => FormatName(f, (f.StartAt + index).ToString().PadLeft(width, '0')),
        _ => throw new ArgumentOutOfRangeException(nameof(rule)),
    };

    private static string FormatName(Format f, string number)
        => f.NumberAfter ? $"{f.BaseName} {number}" : $"{number} {f.BaseName}";

    private static string? Check(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return "A name can't be empty.";
        if (name.Length > 255) return "That name is too long.";
        if (name.IndexOfAny(System.IO.Path.GetInvalidFileNameChars()) >= 0)
            return "A name can't contain any of these characters: \\ / : * ? \" < > |";
        if (name.EndsWith('.') || name.EndsWith(' ')) return "A name can't end with a dot or a space.";
        if (Reserved.Contains(name) || Reserved.Contains(Split(name, false).Stem)) return $"“{name}” is reserved by Windows.";
        return null;
    }

    private static (string Stem, string Ext) Split(string name, bool folder)
    {
        if (folder) return (name, "");
        string ext = System.IO.Path.GetExtension(name);
        if (ext.Length == name.Length) ext = ""; // ".gitignore" is a name, not an extension
        return (name[..^ext.Length], ext);
    }

    private static string Normalize(string path) => System.IO.Path.TrimEndingDirectorySeparator(path);
}
