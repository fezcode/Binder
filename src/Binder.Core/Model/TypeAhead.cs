namespace Binder.Core.Model;

/// <summary>What typing in a folder does: spell out a name's start, or jump by first letter on every key.</summary>
public enum TypeAheadMode { Name, FirstLetter }

/// <summary>Type a name's first letters to jump to it, as in Finder and Explorer.</summary>
public static class TypeAhead
{
    /// <summary>The letters to look for after <paramref name="typed"/>: in <see cref="TypeAheadMode.Name"/> they build
    /// up until a pause (<paramref name="fresh"/>); in <see cref="TypeAheadMode.FirstLetter"/> only the last key counts.</summary>
    public static string Prefix(string current, bool fresh, char typed, TypeAheadMode mode) =>
        fresh || mode == TypeAheadMode.FirstLetter ? typed.ToString() : current + typed;

    /// <summary>
    /// True when <paramref name="name"/> starts with <paramref name="prefix"/>, ignoring case. Culture-neutral rules
    /// come first: under Turkish rules "i" and "I" are different letters, so typing "i" would never find "Images".
    /// The current culture's rules still count, for letters only it pairs up.
    /// </summary>
    public static bool Matches(string name, string prefix) =>
        name.StartsWith(prefix, StringComparison.InvariantCultureIgnoreCase)
        || name.StartsWith(prefix, StringComparison.CurrentCultureIgnoreCase);

    /// <summary>
    /// The row to select for <paramref name="prefix"/>, or -1. A single letter starts after the selected row, so
    /// typing it again cycles through the matches; a longer prefix starts at the selected row, and one letter repeated
    /// cycles too when no name starts with the repeat. Null names (group
    /// headers and other note rows) never match.
    /// </summary>
    public static int Find(IReadOnlyList<string?> names, int selected, string prefix)
    {
        if (names.Count == 0 || prefix.Length == 0) return -1;
        if (prefix.Length == 1) return Search(names, selected + 1, prefix);
        int found = Search(names, Math.Max(selected, 0), prefix);
        // The same letter typed quickly ("ww") with no such name means "the next W", not a dead end.
        if (found < 0 && prefix.All(c => char.ToUpperInvariant(c) == char.ToUpperInvariant(prefix[0])))
            found = Search(names, selected + 1, prefix[..1]);
        return found;
    }

    private static int Search(IReadOnlyList<string?> names, int from, string prefix)
    {
        for (int n = 0; n < names.Count; n++)
        {
            int i = ((from + n) % names.Count + names.Count) % names.Count;
            if (names[i] is { } name && Matches(name, prefix)) return i;
        }
        return -1;
    }
}
