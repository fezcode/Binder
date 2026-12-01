using System.Globalization;

namespace Binder.Core.Formatting;

/// <summary>Cuts long names from the middle ("request-and-f…s-page2.json"), keeping the end visible.</summary>
public static class NameTruncator
{
    private const string Ellipsis = "…";

    public static string MiddleTruncate(string name, double maxWidth, Func<string, double> measure)
    {
        if (measure(name) <= maxWidth) return name;

        // Work in text elements so emoji and combining marks are never split.
        var elements = new List<string>();
        var e = StringInfo.GetTextElementEnumerator(name);
        while (e.MoveNext()) elements.Add((string)e.Current);

        string Candidate(int keep)
        {
            int head = (int)Math.Floor(keep * 0.4);
            int tail = keep - head;
            return string.Concat(elements.Take(head)) + Ellipsis + string.Concat(elements.Skip(elements.Count - tail));
        }

        int lo = 0, hi = elements.Count - 1;
        while (lo < hi)
        {
            int mid = (lo + hi + 1) / 2;
            if (measure(Candidate(mid)) <= maxWidth) lo = mid; else hi = mid - 1;
        }
        return Candidate(lo);
    }
}
