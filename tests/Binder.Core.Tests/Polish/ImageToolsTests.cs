using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.CompilerServices;
using Binder.Core.Polish;

namespace Binder.Core.Tests.Polish;

public class ImageToolsTests
{
    [Theory]
    [InlineData("a.jpg", true)]
    [InlineData("a.JPEG", true)]
    [InlineData("a.png", true)]
    [InlineData("a.bmp", true)]
    [InlineData("a.gif", true)]
    [InlineData("a.tif", true)]
    [InlineData("a.tiff", true)]
    [InlineData("a.webp", false)]
    [InlineData("a.txt", false)]
    public void CanRotate_KnowsTheFormats(string name, bool expected) =>
        Assert.Equal(expected, ImageTools.CanRotate(name));

    private static string MakeMarkedPng(TempTree t)
    {
        string path = Path.Combine(t.Root, "wide.png");
        using var bmp = new Bitmap(20, 10, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp)) g.Clear(Color.White);
        bmp.SetPixel(0, 0, Color.Red); // top-left corner
        bmp.Save(path, ImageFormat.Png);
        return path;
    }

    // GDI+ reads the stream lazily, so it has to outlive the bitmap (a MemoryStream needs no disposing).
    private static Bitmap Load(string path) => new(new MemoryStream(File.ReadAllBytes(path)));

    [Fact]
    public void Rotate_Clockwise_MovesTopLeftToTopRight()
    {
        using var t = new TempTree();
        string png = MakeMarkedPng(t);

        ImageTools.Rotate(png, clockwise: true);

        using var bmp = Load(png);
        Assert.Equal(new Size(10, 20), bmp.Size);
        Assert.Equal(ImageFormat.Png, bmp.RawFormat);
        Assert.Equal(Color.Red.ToArgb(), bmp.GetPixel(9, 0).ToArgb());
        Assert.Equal(Color.White.ToArgb(), bmp.GetPixel(0, 0).ToArgb());
        Assert.Single(Directory.GetFiles(t.Root)); // no temp file left behind
    }

    [Fact]
    public void Rotate_CounterClockwise_MovesTopLeftToBottomLeft()
    {
        using var t = new TempTree();
        string png = MakeMarkedPng(t);

        ImageTools.Rotate(png, clockwise: false);

        using var bmp = Load(png);
        Assert.Equal(new Size(10, 20), bmp.Size);
        Assert.Equal(Color.Red.ToArgb(), bmp.GetPixel(0, 19).ToArgb());
    }

    [Fact]
    public void Rotate_JpegWithExifOrientation_AppliesItAndResetsTo1()
    {
        using var t = new TempTree();
        string jpg = Path.Combine(t.Root, "photo.jpg");
        using (var bmp = new Bitmap(20, 10))
        {
            using (var g = Graphics.FromImage(bmp)) g.Clear(Color.Gray);
            var item = (PropertyItem)RuntimeHelpers.GetUninitializedObject(typeof(PropertyItem));
            item.Id = 0x0112; item.Type = 3; item.Len = 2; item.Value = BitConverter.GetBytes((ushort)6); // shown rotated 90° clockwise
            bmp.SetPropertyItem(item);
            bmp.Save(jpg, ImageFormat.Jpeg);
        }

        ImageTools.Rotate(jpg, clockwise: true);

        using var result = Load(jpg);
        Assert.Equal(ImageFormat.Jpeg, result.RawFormat);
        Assert.Equal(new Size(20, 10), result.Size); // 90° from EXIF + 90° more
        Assert.Equal((ushort)1, BitConverter.ToUInt16(result.GetPropertyItem(0x0112)!.Value!));
    }

    [Fact]
    public void Rotate_NotAnImage_ThrowsAndLeavesTheFileAlone()
    {
        using var t = new TempTree();
        string fake = Path.Combine(t.Root, "fake.png");
        File.WriteAllText(fake, "not an image");

        Assert.Throws<IOException>(() => ImageTools.Rotate(fake, true));
        Assert.Equal("not an image", File.ReadAllText(fake));
        Assert.Single(Directory.GetFiles(t.Root));
    }
}
