using Binder.Core.Model;

namespace Binder.Core.Tests;

public class MarqueeTests
{
    [Theory]
    [InlineData(10, 30, 4, 24, 100, 0, 1)]     // touches rows 0 and 1
    [InlineData(30, 10, 4, 24, 100, 0, 1)]     // dragged upwards: same
    [InlineData(29, 29, 4, 24, 100, 1, 1)]     // a line inside row 1
    [InlineData(0, 5000, 4, 24, 10, 0, 9)]     // past the end: clamped to the rows there are
    public void RowRange_CoversEveryRowTheBoxTouches(double y1, double y2, double top, double height, int count, int first, int last) =>
        Assert.Equal((first, last), Marquee.RowRange(y1, y2, top, height, count));

    [Theory]
    [InlineData(0, 3, 4, 24, 10)]      // above the first row (in the padding)
    [InlineData(300, 400, 4, 24, 10)]  // below the last row
    public void RowRange_OutsideTheRows_IsNull(double y1, double y2, double top, double height, int count) =>
        Assert.Null(Marquee.RowRange(y1, y2, top, height, count));

    // A grid of 100×120 tiles every 110×130 (10 px gaps), 4 per row, starting at (8, 6), 10 items.
    private static readonly Marquee.Grid Tiles = new(OriginX: 8, OriginY: 6, StrideX: 110, StrideY: 130, TileWidth: 100, TileHeight: 120, Columns: 4, Count: 10);

    [Fact]
    public void GridHits_EveryTileTheBoxTouches()
    {
        // From inside tile 0 to inside tile 5 (row 1, column 1): tiles 0, 1, 4, 5.
        Assert.Equal([0, 1, 4, 5], Marquee.GridHits(Tiles, 20, 20, 130, 150).Order());
        // Dragged the other way round: the same.
        Assert.Equal([0, 1, 4, 5], Marquee.GridHits(Tiles, 130, 150, 20, 20).Order());
    }

    [Fact]
    public void GridHits_TheGapsBetweenTilesTouchNothing() =>
        Assert.Empty(Marquee.GridHits(Tiles, 109, 0, 117, 400)); // inside the column gap 108..118

    [Fact]
    public void GridHits_StopsAtTheLastItem_AndTheLastColumn()
    {
        // The whole area: 10 items, the last row only half full.
        Assert.Equal(Enumerable.Range(0, 10), Marquee.GridHits(Tiles, 0, 0, 5000, 5000).Order());
        // Right of the 4th column there are no tiles.
        Assert.Empty(Marquee.GridHits(Tiles, 450, 0, 600, 400));
    }

    [Fact]
    public void Apply_ReplacesTheSelection_OrTogglesWithCtrl()
    {
        var before = new HashSet<int> { 1, 2 };
        var hits = new HashSet<int> { 2, 3 };
        Assert.Equal([2, 3], Marquee.Apply(before, hits, toggle: false).Order());
        Assert.Equal([1, 3], Marquee.Apply(before, hits, toggle: true).Order()); // Explorer: Ctrl flips what the box covers
    }

    [Fact]
    public void Started_OnlyAfterTheMouseReallyMoves()
    {
        Assert.False(Marquee.Started(10, 10, 12, 13));
        Assert.True(Marquee.Started(10, 10, 16, 10));
    }
}
