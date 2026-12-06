using Binder.Core.Model;

namespace Binder.Core.Tests.Model;

public class ChildTowardTests
{
    [Theory]
    [InlineData(@"D:\Work", @"D:\Work\Project", @"D:\Work\Project")]                 // Back or Up one level
    [InlineData(@"D:\Work", @"D:\Work\Project\src\app", @"D:\Work\Project")]       // a parent crumb several levels up
    [InlineData(@"D:\", @"D:\Work\Project", @"D:\Work")]                           // a drive root
    [InlineData(@"d:\work\", @"D:\Work\Project", @"D:\Work\Project")]              // case and a trailing slash
    public void ThePreviousFolder_SelectsTheChildLeadingBackToIt(string arrived, string left, string expected) =>
        Assert.Equal(expected, Locations.ChildToward(arrived, left));

    [Theory]
    [InlineData(@"D:\Work", @"D:\Work")]            // the same folder (refresh)
    [InlineData(@"D:\Work\Project", @"D:\Work")]    // went down, not up
    [InlineData(@"D:\Work", @"D:\Workshop\x")]      // a sibling whose name starts the same
    [InlineData(@"D:\Work", @"E:\Work\x")]
    [InlineData(@"binder:thispc", @"D:\Work")]      // virtual places have no children by path
    [InlineData(@"D:\Work", null)]
    public void OtherwiseNothing(string arrived, string? left) => Assert.Null(Locations.ChildToward(arrived, left));
}
