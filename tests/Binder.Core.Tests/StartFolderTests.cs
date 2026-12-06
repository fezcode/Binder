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
}
