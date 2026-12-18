using Binder.Core.Settings;

namespace Binder.Core.Tests;

public class StartFolderTests
{
    private const string Home = @"C:\Users\someone", Last = @"D:\Work\Project";

    [Fact]
    public void ByDefault_ANewWindowOpensHome_NotTheLastFolder()
    {
        var s = new BinderSettings { LastFolder = Last };
        Assert.False(s.ReopenLastFolder);
        Assert.Equal(Home, s.StartFolder(Home, _ => true));
    }

    [Fact]
    public void WhenTurnedOn_TheLastFolderReopens_IfItIsStillThere()
    {
        var s = new BinderSettings { LastFolder = Last, ReopenLastFolder = true };
        Assert.Equal(Last, s.StartFolder(Home, _ => true));
        Assert.Equal(Home, s.StartFolder(Home, _ => false));
        Assert.Equal(Home, new BinderSettings { ReopenLastFolder = true }.StartFolder(Home, _ => true));
    }

    [Fact]
    public void OldSettingsFiles_WithoutTheSwitch_LoadWithItOff()
    {
        using var t = new TempTree();
        string file = t.File("settings.json", 0);
        new BinderSettings { LastFolder = @"D:\Work" }.Save(file);
        // A file written before the switch existed: the same, without its line.
        File.WriteAllLines(file, File.ReadAllLines(file).Where(l => !l.Contains("ReopenLastFolder")));
        var s = BinderSettings.Load(file);
        Assert.Equal(@"D:\Work", s.LastFolder);
        Assert.False(s.ReopenLastFolder);
    }
    [Fact]
    public void WhileTheSwitchIsOff_OpeningAFolderLeavesNoTrace()
    {
        var s = new BinderSettings();
        s.NoteFolder(Last);
        Assert.Null(s.LastFolder);
    }

    [Fact]
    public void WhileTheSwitchIsOn_OpeningAFolderIsRemembered()
    {
        var s = new BinderSettings { ReopenLastFolder = true };
        s.NoteFolder(Last);
        Assert.Equal(Last, s.LastFolder);
    }

    [Fact]
    public void TurningTheSwitchOff_ForgetsTheSavedFolder()
    {
        var s = new BinderSettings { ReopenLastFolder = true, LastFolder = Last };
        s.SetReopenLastFolder(false, Last);
        Assert.False(s.ReopenLastFolder);
        Assert.Null(s.LastFolder);
    }

    [Fact]
    public void TurningTheSwitchOn_RemembersTheFolderShownNow()
    {
        var s = new BinderSettings();
        s.SetReopenLastFolder(true, Last);
        Assert.True(s.ReopenLastFolder);
        Assert.Equal(Last, s.LastFolder);
    }

    [Fact]
    public void AChosenHomeFolder_IsWhereNewWindowsOpen_WhileItIsStillThere()
    {
        var s = new BinderSettings { HomeFolder = @"E:\Projects" };
        Assert.Equal(@"E:\Projects", s.StartFolder(Home, _ => true));
        Assert.Equal(Home, s.StartFolder(Home, _ => false));
        Assert.Equal("binder:thispc", new BinderSettings { HomeFolder = "binder:thispc" }.StartFolder(Home, _ => true));
    }

    [Fact]
    public void ReopeningTheLastFolder_WinsOverTheChosenHome_AndFallsBackToIt()
    {
        var s = new BinderSettings { HomeFolder = @"E:\Projects", ReopenLastFolder = true, LastFolder = Last };
        Assert.Equal(Last, s.StartFolder(Home, _ => true));
        Assert.Equal(@"E:\Projects", s.StartFolder(Home, p => p != Last));
    }

    [Fact]
    public void OldSettingsFiles_WithoutAHomeFolder_OpenTheUsersHome()
    {
        using var t = new TempTree();
        string file = t.File("settings.json", 0);
        new BinderSettings().Save(file);
        Assert.Null(BinderSettings.Load(file).HomeFolder);
    }
}
