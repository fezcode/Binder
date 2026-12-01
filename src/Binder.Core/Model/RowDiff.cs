namespace Binder.Core.Model;

/// <summary>
/// Plans how to turn the list's current rows into new rows with in-place removes and inserts, so that
/// expand/collapse and live refresh keep scroll position and selection. When rows were reordered (sorting)
/// or most of the list changed (navigation), it asks for a reset instead.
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

        var newSet = new HashSet<string>(newKeys, StringComparer.Ordinal);
        var oldSet = new HashSet<string>(oldKeys, StringComparer.Ordinal);

        var remove = new List<int>();
        for (int i = oldKeys.Count - 1; i >= 0; i--)
            if (!newSet.Contains(oldKeys[i])) remove.Add(i);

        var insert = new List<int>();
        for (int i = 0; i < newKeys.Count; i++)
            if (!oldSet.Contains(newKeys[i])) insert.Add(i);

        // Rows present in both lists must keep their relative order, otherwise only a reset is correct.
        var survivorsOld = oldKeys.Where(newSet.Contains);
        var survivorsNew = newKeys.Where(oldSet.Contains);
        if (!survivorsOld.SequenceEqual(survivorsNew, StringComparer.Ordinal)) return ResetPlan;

        // Rebuilding is cheaper than thousands of individual collection notifications.
        if (remove.Count + insert.Count > 500 && remove.Count + insert.Count > newKeys.Count / 2) return ResetPlan;

        return new Plan(false, remove, insert);
    }
}
