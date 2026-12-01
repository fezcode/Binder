namespace Binder.Core.Tests;

public class TempTreeTests
{
    [Fact]
    public void TempTree_CreatesFilesWithSizeAndDate()
    {
        string root;
        var when = new DateTime(2026, 10, 7, 18, 29, 0);
        using (var t = new TempTree())
        {
            root = t.Root;
            t.Dir("PROJ-400");
            string f = t.File(@"PROJ-400\monitor.json", 1024, when);
            Assert.True(Directory.Exists(Path.Combine(t.Root, "PROJ-400")));
            Assert.Equal(1024, new FileInfo(f).Length);
            Assert.Equal(when, File.GetLastWriteTime(f));
        }
        Assert.False(Directory.Exists(root));
    }
}
