namespace Binder.Core.Model;

/// <summary>
/// Plans how to turn the list's current rows into new rows with in-place removes and inserts, so that
/// expand/collapse and live refresh keep scroll position and selection. Rows that changed position are
/// removed and re-inserted; only when most of the list changes (navigation, a new sort) is a reset cheaper.
/// </summary>
public static class RowDiff
{
    /// <param name="RemoveAt">Indices into the old list, descending — apply first.</param>
    /// <param name="InsertAt">Indices into the new list, ascending — apply after the removes.</param>
    public sealed record Plan(bool Reset, IReadOnlyList<int> RemoveAt, IReadOnlyList<int> InsertAt);

    private static readonly Plan ResetPlan = new(true, [], []);

    public static Plan Compute(IReadOnlyList<string> oldKeys, IReadOnlyList<string> newKeys)
    {
        if (oldKeys.Count == 0) return newKeys.Count == 0 ? new Plan(false, [], []) : ResetPlan;

        var newIndex = new Dictionary<string, int>(newKeys.Count, StringComparer.Ordinal);
        for (int i = 0; i < newKeys.Count; i++) newIndex[newKeys[i]] = i;

        // Survivors in old order, as their positions in the new list. The longest increasing run of those
        // positions can stay where it is; every other survivor moved.
        var survivorOld = new List<int>();
        var survivorNew = new List<int>();
        for (int i = 0; i < oldKeys.Count; i++)
            if (newIndex.TryGetValue(oldKeys[i], out int j)) { survivorOld.Add(i); survivorNew.Add(j); }
        var stays = LongestIncreasing(survivorNew);

        var keepOld = new HashSet<int>();
        var keepNew = new HashSet<int>();
        foreach (int s in stays) { keepOld.Add(survivorOld[s]); keepNew.Add(survivorNew[s]); }

        var remove = new List<int>();
        for (int i = oldKeys.Count - 1; i >= 0; i--) if (!keepOld.Contains(i)) remove.Add(i);
        var insert = new List<int>();
        for (int i = 0; i < newKeys.Count; i++) if (!keepNew.Contains(i)) insert.Add(i);

        // Rebuilding is cheaper than thousands of individual collection notifications.
        int changes = remove.Count + insert.Count;
        if (changes > 500 && changes > newKeys.Count / 2) return ResetPlan;
        return new Plan(false, remove, insert);
    }

    /// <summary>Indices (into <paramref name="seq"/>) of one longest strictly increasing subsequence. O(n log n).</summary>
    private static List<int> LongestIncreasing(List<int> seq)
    {
        var tails = new List<int>();          // index into seq of the smallest tail for each length
        var previous = new int[seq.Count];
        for (int i = 0; i < seq.Count; i++)
        {
            int lo = 0, hi = tails.Count;
            while (lo < hi)
            {
                int mid = (lo + hi) / 2;
                if (seq[tails[mid]] < seq[i]) lo = mid + 1; else hi = mid;
            }
            previous[i] = lo > 0 ? tails[lo - 1] : -1;
            if (lo == tails.Count) tails.Add(i); else tails[lo] = i;
        }
        var result = new List<int>();
        for (int k = tails.Count > 0 ? tails[^1] : -1; k >= 0; k = previous[k]) result.Add(k);
        result.Reverse();
        return result;
    }
}
