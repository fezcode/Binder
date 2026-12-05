using Binder.Core.Model;

namespace Binder.Core.Tests;

public class HistoryMenuTests
{
    private static NavigationHistory Make(params string[] paths)
    {
        var h = new NavigationHistory();
        foreach (var p in paths) h.Navigate(p);
        return h;
    }

    [Fact]
    public void BackList_IsNewestFirst_ForwardList_NearestFirst()
    {
        var h = Make(@"C:\a", @"C:\b", @"C:\c", @"C:\d");
        h.GoBack(); // at c
        Assert.Equal([@"C:\b", @"C:\a"], h.BackList);
        Assert.Equal([@"C:\d"], h.ForwardList);
    }

    [Fact]
    public void Jump_MovesSeveralSteps_AndKeepsTheRest()
    {
        var h = Make(@"C:\a", @"C:\b", @"C:\c", @"C:\d");
        Assert.Equal(@"C:\b", h.Jump(-2));
        Assert.Equal(@"C:\b", h.Current);
        Assert.Equal([@"C:\c", @"C:\d"], h.ForwardList);
        Assert.Equal(@"C:\d", h.Jump(2));
    }

    [Fact]
    public void Jump_OutOfRange_Throws()
    {
        var h = Make(@"C:\a", @"C:\b");
        Assert.Throws<ArgumentOutOfRangeException>(() => h.Jump(-2));
        Assert.Throws<ArgumentOutOfRangeException>(() => h.Jump(1));
    }
}
