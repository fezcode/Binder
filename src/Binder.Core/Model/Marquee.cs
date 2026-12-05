namespace Binder.Core.Model;

/// <summary>Rubber-band ("marquee") selection maths: which rows a box covers, and the selection it makes.</summary>
public static class Marquee
{
    /// <summary>How far the mouse must move before a press becomes a box (as Windows' drag threshold).</summary>
    public const double Threshold = 4;

    public static bool Started(double x0, double y0, double x1, double y1) =>
        Math.Abs(x1 - x0) > Threshold || Math.Abs(y1 - y0) > Threshold;

    /// <summary>
    /// The first and last row (fixed-height rows starting at <paramref name="top"/>) a box from y1 to y2 touches, in
    /// content coordinates; null when it touches none.
    /// </summary>
    public static (int First, int Last)? RowRange(double y1, double y2, double top, double rowHeight, int count)
    {
        if (count <= 0 || rowHeight <= 0) return null;
        double lo = Math.Min(y1, y2) - top, hi = Math.Max(y1, y2) - top;
        if (hi < 0 || lo >= count * rowHeight) return null;
        int first = Math.Max(0, (int)Math.Floor(lo / rowHeight));
        int last = Math.Min(count - 1, (int)Math.Floor(hi / rowHeight));
        return first <= last ? (first, last) : null;
    }

    /// <summary>The box's selection: just what it covers, or with Ctrl the earlier selection with the covered items flipped.</summary>
    public static IReadOnlySet<int> Apply(IReadOnlySet<int> before, IReadOnlySet<int> hits, bool toggle)
    {
        if (!toggle) return hits;
        var result = new HashSet<int>(before);
        result.SymmetricExceptWith(hits);
        return result;
    }
}
