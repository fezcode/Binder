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
