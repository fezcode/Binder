namespace Binder.Core.Model;

/// <summary>"Select by pattern": <c>*</c> and <c>?</c> wildcards, case-insensitive, several patterns split by ; or ,.</summary>
public static class SelectionPattern
{
    private static readonly char[] Separators = [';', ','];

    /// <summary>
    /// True if <paramref name="name"/> matches any of the patterns. Patterns are taken literally apart from the
    /// wildcards (so "*.*" needs a dot). An empty pattern matches nothing.
    /// </summary>
    public static bool Matches(string name, string pattern)
    {
        if (string.IsNullOrWhiteSpace(pattern)) return false;
        foreach (var part in pattern.Split(Separators, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            if (Glob(name, part)) return true;
        return false;
    }

    // Classic linear wildcard match: on a mismatch, backtrack to the last '*' and let it swallow one more character.
    private static bool Glob(string s, string p)
    {
        int si = 0, pi = 0, star = -1, mark = 0;
        while (si < s.Length)
        {
            if (pi < p.Length && (p[pi] == '?' || CharEq(p[pi], s[si]))) { si++; pi++; }
            else if (pi < p.Length && p[pi] == '*') { star = pi++; mark = si; }
            else if (star >= 0) { pi = star + 1; si = ++mark; }
            else return false;
        }
        while (pi < p.Length && p[pi] == '*') pi++;
        return pi == p.Length;
    }

    private static bool CharEq(char a, char b)
        => a == b || char.ToUpperInvariant(a) == char.ToUpperInvariant(b);
}
