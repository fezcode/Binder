using Binder.Core.Model;

namespace Binder.Core.Tests;

public class NavigationTests
{
    [Fact]
    public void History_BackForward()
    {
        var h = new NavigationHistory();
        h.Navigate("A"); h.Navigate("B"); h.Navigate("C");
        Assert.True(h.CanGoBack);
        Assert.Equal("B", h.GoBack());
        Assert.Equal("A", h.GoBack());
        Assert.False(h.CanGoBack);
        Assert.Equal("B", h.GoForward());
        Assert.Equal("B", h.Current);
        h.Navigate("D");
        Assert.False(h.CanGoForward);
        Assert.Equal("B", h.GoBack());
    }

    [Fact]
    public void History_IgnoresSamePath()
    {
        var h = new NavigationHistory();
        h.Navigate(@"C:\x"); h.Navigate(@"c:\X");
        Assert.False(h.CanGoBack);
    }

    [Fact]
    public void Breadcrumb_ForFolderAndFile()
    {
        var c = Breadcrumb.Build(@"D:\Workhammer\binder", @"D:\Workhammer\binder\a.txt", _ => "Data (D:)");
        Assert.Equal(["Data (D:)", "Workhammer", "binder", "a.txt"], c.Select(x => x.Name));
        Assert.Equal(@"D:\", c[0].Path);
        Assert.Equal(@"D:\Workhammer", c[1].Path);
        Assert.True(c[0].IsDrive);
        Assert.False(c[3].IsDrive);
    }

    [Fact]
    public void Breadcrumb_DriveRootOnly()
    {
        var c = Breadcrumb.Build(@"C:\", null, _ => "Local Disk (C:)");
        Assert.Equal(["Local Disk (C:)"], c.Select(x => x.Name));
    }

    [Fact]
    public void LatestOnly_DropsSupersededResults()
    {
        var l = new LatestOnly();
        var t1 = l.Begin();
        var t2 = l.Begin();
        Assert.False(l.IsCurrent(t1));
        Assert.True(t1.IsCancellationRequested);
        Assert.True(l.IsCurrent(t2));
    }

    [Fact]
    public void NearestExisting_WalksUpToExistingParent()
    {
        using var t = new TempTree();
        string a = t.Dir("a");
        Assert.Equal(a, Locations.NearestExisting(Path.Combine(a, "b", "c")));
    }

    [Fact]
    public void NearestExisting_MissingDriveGoesHome() =>
        Assert.Equal(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), Locations.NearestExisting(@"Q:\nothing\here"));

    [Fact]
    public void TryNormalize_ExpandsEnvVarsAndQuotes()
    {
        Assert.Equal(Path.GetTempPath().TrimEnd('\\'), Locations.TryNormalize("%TEMP%"));
        Assert.Equal(@"C:\Windows", Locations.TryNormalize("\"C:\\Windows\""));
        Assert.Equal(@"C:\", Locations.TryNormalize("C:"));
        Assert.Null(Locations.TryNormalize(@"Q:\nope"));
        Assert.Null(Locations.TryNormalize("relative\\path"));
        Assert.Null(Locations.TryNormalize("   "));
    }
}
