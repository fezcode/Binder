using System.Drawing;
using System.Drawing.Imaging;
using Binder.Core.Shell;

namespace Binder.Core.Tests.Shell;

public class ShellPropertiesTests
{
    private static string MakeJpeg(TempTree t, string name = "photo.jpg")
    {
        string path = Path.Combine(t.Root, name);
        using var bmp = new Bitmap(64, 32);
        using (var g = Graphics.FromImage(bmp)) g.Clear(Color.Teal);
        bmp.Save(path, ImageFormat.Jpeg);
        return path;
    }

    [Fact]
    public void Read_Jpeg_ReportsDimensions()
    {
        using var t = new TempTree();
        var info = ShellProperties.Read(MakeJpeg(t));

        Assert.Equal("64 × 32", info.Dimensions);
        Assert.Null(info.Duration);
    }

    [Fact]
    public void Read_MissingFile_IsAllNull()
    {
        var info = ShellProperties.Read(Path.Combine(Path.GetTempPath(), "binder-tests", Guid.NewGuid().ToString("N"), "nope.jpg"));
        Assert.Equal(new MediaInfo(null, null, null, null), info);
    }

    [Fact]
    public void Read_PlainTextFile_HasNoMediaValues()
    {
        using var t = new TempTree();
        string txt = t.File("notes.txt", 10);
        var info = ShellProperties.Read(txt);
        Assert.Null(info.Dimensions);
        Assert.Null(info.Duration);
    }

    [Fact]
    public void WriteComment_RoundTripsOnAJpeg_AndClears()
    {
        using var t = new TempTree();
        string jpg = MakeJpeg(t);

        if (!ShellProperties.WriteComment(jpg, "Sunset at the pier ☀"))
            return; // this machine's JPEG property handler won't write: nothing more to check

        Assert.Equal("Sunset at the pier ☀", ShellProperties.Read(jpg).Comment);
        Assert.Equal("64 × 32", ShellProperties.Read(jpg).Dimensions); // still a readable image

        Assert.True(ShellProperties.WriteComment(jpg, null));
        Assert.Null(ShellProperties.Read(jpg).Comment);
    }

    [Fact]
    public void WriteComment_MissingFile_ReturnsFalse() =>
        Assert.False(ShellProperties.WriteComment(Path.Combine(Path.GetTempPath(), "binder-tests", Guid.NewGuid().ToString("N"), "nope.jpg"), "x"));
}
