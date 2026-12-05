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

    /// <summary>Tiles laid out row by row: tile i is at column i % Columns, row i / Columns, every Stride, Tile sized.</summary>
    public readonly record struct Grid(double OriginX, double OriginY, double StrideX, double StrideY, double TileWidth, double TileHeight, int Columns, int Count);

    /// <summary>
    /// The tiles a box from (x1, y1) to (x2, y2) in content coordinates touches. Worked out from the layout, so it's as
    /// quick for a tile scrolled out of view as for one on screen, and nothing has to be measured.
    /// </summary>
    public static HashSet<int> GridHits(Grid g, double x1, double y1, double x2, double y2)
    {
        var hits = new HashSet<int>();
        if (g.Count <= 0 || g.Columns <= 0 || g.StrideX <= 0 || g.StrideY <= 0) return hits;
        double left = Math.Min(x1, x2) - g.OriginX, right = Math.Max(x1, x2) - g.OriginX;
        double top = Math.Min(y1, y2) - g.OriginY, bottom = Math.Max(y1, y2) - g.OriginY;
        int rows = (g.Count + g.Columns - 1) / g.Columns;
        // A tile is touched when the box overlaps [k·stride, k·stride + size].
        int c0 = Math.Max(0, (int)Math.Ceiling((left - g.TileWidth) / g.StrideX)), c1 = Math.Min(g.Columns - 1, (int)Math.Floor(right / g.StrideX));
        int r0 = Math.Max(0, (int)Math.Ceiling((top - g.TileHeight) / g.StrideY)), r1 = Math.Min(rows - 1, (int)Math.Floor(bottom / g.StrideY));
        for (int r = r0; r <= r1; r++)
            for (int c = c0; c <= c1; c++)
            {
                int i = r * g.Columns + c;
                if (i < g.Count) hits.Add(i);
            }
        return hits;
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
