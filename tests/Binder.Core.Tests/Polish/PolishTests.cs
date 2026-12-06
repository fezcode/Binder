using System.Drawing;
using System.Drawing.Imaging;
using System.Text;
using Binder.Core.Polish;

namespace Binder.Core.Tests.Polish;

public class TagsTests
{
    [Fact]
    public void Tags_RoundTrip_KeepsContentAndDate()
    {
        using var t = new TempTree();
        var when = new DateTime(2026, 10, 7, 18, 29, 0);
        string f = t.File("tagged.txt", 5, when);
        Assert.Empty(Tags.Read(f));
        Assert.True(Tags.Write(f, [TagColor.Red, TagColor.Blue]));
        Assert.Equal([TagColor.Red, TagColor.Blue], Tags.Read(f));
        Assert.Equal(5, new FileInfo(f).Length);
        Assert.Equal(when, File.GetLastWriteTime(f));
    }

    [Fact]
    public void Tags_ToggleOff_RemovesStream()
    {
        using var t = new TempTree();
        string f = t.File("a.txt");
        Assert.True(Tags.Toggle(f, TagColor.Green));
        Assert.Equal([TagColor.Green], Tags.Read(f));
        Assert.True(Tags.Toggle(f, TagColor.Green));
        Assert.Empty(Tags.Read(f));
        Assert.False(File.Exists(f + ":Binder.Tags"));
    }

    [Fact]
    public void Tags_ReadOnlyFile_RestoresAttribute()
    {
        using var t = new TempTree();
        string f = t.File("ro.txt");
        File.SetAttributes(f, FileAttributes.ReadOnly);
        try
        {
            Assert.True(Tags.Write(f, [TagColor.Purple]));
            Assert.True(File.GetAttributes(f).HasFlag(FileAttributes.ReadOnly));
            Assert.Equal([TagColor.Purple], Tags.Read(f));
        }
        finally { File.SetAttributes(f, FileAttributes.Normal); }
    }

    [Fact]
    public void Tags_Folder_Works()
    {
        using var t = new TempTree();
        string d = t.Dir("D");
        Assert.True(Tags.Write(d, [TagColor.Orange]));
        Assert.Equal([TagColor.Orange], Tags.Read(d));
    }

    [Fact]
    public void Tags_Unsupported_ReturnsFalse() => Assert.False(Tags.Write(@"Q:\no\such\drive.txt", [TagColor.Red]));

    [Fact]
    public void Read_LooksOnlyAtTheStartOfTheStream_SoAHugeOneCantFillMemory()
    {
        using var t = new TempTree();
        string f = t.File("big.txt", 1);
        File.WriteAllText(f + ":Binder.Tags", "Red," + new string('x', 1_000_000) + ",Blue"); // as a file from a share could carry
        Assert.Equal([TagColor.Red], Tags.Read(f));
    }

    [Fact]
    public void Read_AFileWithoutTags_IsEmpty_AndAMissingFileToo()
    {
        using var t = new TempTree();
        Assert.Empty(Tags.Read(t.File("plain.txt", 1)));
        Assert.Empty(Tags.Read(Path.Combine(t.Root, "gone.txt")));
    }
}

public class PreviewTests
{
    [Fact]
    public void TextPreview_Utf8AndUtf16()
    {
        using var t = new TempTree();
        string a = t.File("a.txt"); File.WriteAllText(a, "héllo", new UTF8Encoding(false));
        string b = t.File("b.txt"); File.WriteAllText(b, "wörld", Encoding.Unicode);
        Assert.Equal("héllo", TextPreview.Read(a));
        Assert.Equal("wörld", TextPreview.Read(b));
    }

    [Fact]
    public void TextPreview_Binary_IsNull()
    {
        using var t = new TempTree();
        string f = t.File("x.bin"); File.WriteAllBytes(f, [0x4D, 0x5A, 0, 0, 3, 0]);
        Assert.Null(TextPreview.Read(f));
    }

    [Fact]
    public void TextPreview_ReadsAtMost64KB()
    {
        using var t = new TempTree();
        string f = t.File("big.txt"); File.WriteAllText(f, new string('a', 1_000_000));
        Assert.True(TextPreview.Read(f)!.Length <= 65_536);
    }

    [Fact]
    public async Task Thumbnail_OfImage_IsNotBlank()
    {
        using var t = new TempTree();
        string png = Path.Combine(t.Root, "pic.png");
        using (var bmp = new Bitmap(64, 64))
        {
            using (var g = Graphics.FromImage(bmp)) g.Clear(Color.OrangeRed);
            bmp.Save(png, ImageFormat.Png);
        }
        var img = await Thumbnails.GetAsync(png, 96);
        Assert.NotNull(img);
        Assert.Contains(img!.Bgra, b => b != 0);
    }
}
