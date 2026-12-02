using Binder.Core.Places;
using Binder.Core.Polish;

namespace Binder.Core.Tests.Polish;

public class MinorFixTests
{
    [Fact]
    public void OnlineOnlyFile_IsDetected_AndNotPreviewed()
    {
        using var t = new TempTree();
        string f = t.File("cloud.txt");
        File.WriteAllText(f, "hello");
        Assert.False(CloudFiles.IsOnlineOnly(f));
        File.SetAttributes(f, FileAttributes.Offline); // what an online-only cloud placeholder reports
        try
        {
            Assert.True(CloudFiles.IsOnlineOnly(f));
            Assert.Null(TextPreview.Read(f)); // reading would download it
        }
        finally { File.SetAttributes(f, FileAttributes.Normal); }
    }

    [Fact]
    public async Task OnlineOnlyFile_GetsIconNotThumbnail()
    {
        using var t = new TempTree();
        string f = t.File("cloud.txt");
        File.SetAttributes(f, FileAttributes.Offline);
        try { Assert.NotNull(await Thumbnails.GetAsync(f, 96)); } // the icon still shows
        finally { File.SetAttributes(f, FileAttributes.Normal); }
    }

    [Fact]
    public void ZipTempCleanup_RemovesOnlyOldCopies()
    {
        using var t = new TempTree();
        string old = t.Dir(@"zip\old");
        File.WriteAllText(Path.Combine(old, "a.txt"), "x");
        Directory.SetLastWriteTimeUtc(old, DateTime.UtcNow.AddDays(-3));
        string fresh = t.Dir(@"zip\fresh");
        File.WriteAllText(Path.Combine(fresh, "b.txt"), "x");

        int removed = ZipReader.CleanTemp(Path.Combine(t.Root, "zip"), TimeSpan.FromDays(1));

        Assert.Equal(1, removed);
        Assert.False(Directory.Exists(old));
        Assert.True(Directory.Exists(fresh));
    }

    [Fact]
    public void ZipTempCleanup_MissingFolder_IsHarmless() =>
        Assert.Equal(0, ZipReader.CleanTemp(@"Q:\no\such\folder", TimeSpan.FromDays(1)));
}
