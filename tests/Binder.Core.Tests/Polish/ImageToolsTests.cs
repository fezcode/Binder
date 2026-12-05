using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.CompilerServices;
using Binder.Core.Polish;

namespace Binder.Core.Tests.Polish;

public class ImageToolsTests
{
    [Fact]
    public void Jpeg_RotatedFourTimes_IsPixelForPixelTheSame()
    {
        using var t = new TempTree();
        string jpg = Path.Combine(t.Root, "photo.jpg");
        var rng = new Random(7);
        using (var bmp = new System.Drawing.Bitmap(64, 32)) // whole 16-px blocks: rotates without trimming
        {
            for (int y = 0; y < 32; y++)
                for (int x = 0; x < 64; x++)
                    bmp.SetPixel(x, y, System.Drawing.Color.FromArgb(rng.Next(256), rng.Next(256), rng.Next(256)));
            bmp.Save(jpg, System.Drawing.Imaging.ImageFormat.Jpeg);
        }
        var before = Pixels(jpg);
        byte[] scan = ScanData(jpg);
        int[] seen = new int[4];
        for (int i = 0; i < 4; i++) { ImageTools.Rotate(jpg, clockwise: true); seen[i] = JpegOrientation.Read(File.ReadAllBytes(jpg)); }
        Assert.Equal([6, 3, 8, 1], seen);          // right, upside down, left, upright again
        Assert.Equal(scan, ScanData(jpg));          // the compressed image data never changed
        Assert.Equal(before, Pixels(jpg));          // a lossy re-encode would drift every time
    }

    [Fact]
    public void Jpeg_TurnedLeft_GetsOrientation8()
    {
        using var t = new TempTree();
        string jpg = Path.Combine(t.Root, "photo.jpg");
        using (var bmp = new System.Drawing.Bitmap(30, 20)) bmp.Save(jpg, System.Drawing.Imaging.ImageFormat.Jpeg);
        ImageTools.Rotate(jpg, clockwise: false);
        Assert.Equal(8, JpegOrientation.Read(File.ReadAllBytes(jpg)));
        using var check = new System.Drawing.Bitmap(jpg); // still a valid JPEG
        Assert.Equal(30, check.Width);
    }

    /// <summary>Everything from the start-of-scan marker on: the compressed pixels.</summary>
    private static byte[] ScanData(string path)
    {
        byte[] d = File.ReadAllBytes(path);
        for (int i = 2; i + 1 < d.Length; i++)
            if (d[i] == 0xFF && d[i + 1] == 0xDA) return d[i..];
        return [];
    }

    private static int[] Pixels(string path)
    {
        using var bmp = new System.Drawing.Bitmap(path);
        var pixels = new int[bmp.Width * bmp.Height];
        for (int y = 0; y < bmp.Height; y++)
            for (int x = 0; x < bmp.Width; x++)
                pixels[y * bmp.Width + x] = bmp.GetPixel(x, y).ToArgb();
        return pixels;
    }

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
    public void Rotate_JpegWithExifOrientation_TurnsTheTag_NotThePixels()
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
        Assert.Equal(new Size(20, 10), result.Size);                                    // stored pixels untouched
        Assert.Equal((ushort)3, BitConverter.ToUInt16(result.GetPropertyItem(0x0112)!.Value!)); // 90° + 90° = upside down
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
