using Binder.Core.Settings;

namespace Binder.Core.Tests;

public class CrashLogTests
{
    [Fact]
    public void Entries_AreAppended()
    {
        using var t = new TempTree();
        string log = Path.Combine(t.Root, "crash.log");
        CrashLog.Append(log, "one", maxBytes: 1000);
        CrashLog.Append(log, "two", maxBytes: 1000);
        Assert.Equal("one" + "two", File.ReadAllText(log));
    }

    [Fact]
    public void AFullLog_MovesAside_SoAtMostTwoLogsAreKept()
    {
        using var t = new TempTree();
        string log = Path.Combine(t.Root, "crash.log"), old = Path.Combine(t.Root, "crash.old.log");
        for (int i = 0; i < 50; i++) CrashLog.Append(log, new string('x', 30) + i, maxBytes: 100);
        Assert.True(new FileInfo(log).Length <= 100 + 40);
        Assert.True(new FileInfo(old).Length <= 100 + 40);
        Assert.EndsWith("49", File.ReadAllText(log));
        Assert.Equal(2, Directory.GetFiles(t.Root).Length);
    }
}
