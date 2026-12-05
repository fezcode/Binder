using System.Drawing;
using System.Drawing.Imaging;
using System.Text;
using System.Text.RegularExpressions;
using Binder.Core.Polish;

namespace Binder.Core.Tests.Polish;

public class PdfMakerTests
{
    [Fact]
    public void PhoneJpeg_WithOrientationTag_IsUprightInThePdf()
    {
        using var t = new TempTree();
        string jpg = Path.Combine(t.Root, "phone.jpg");
        using (var bmp = new System.Drawing.Bitmap(40, 20))
        {
            // EXIF orientation 6: stored landscape, shown rotated 90° clockwise (portrait).
            var tag = (System.Drawing.Imaging.PropertyItem)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(System.Drawing.Imaging.PropertyItem));
            tag.Id = 0x0112; tag.Type = 3; tag.Len = 2; tag.Value = [6, 0];
            bmp.SetPropertyItem(tag);
            bmp.Save(jpg, System.Drawing.Imaging.ImageFormat.Jpeg);
        }
        string pdf = Path.Combine(t.Root, "out.pdf");
        PdfMaker.FromImages([jpg], pdf);
        string text = System.Text.Encoding.Latin1.GetString(File.ReadAllBytes(pdf));
        Assert.Contains("/Width 20 /Height 40", text);
    }

    private static string MakeImage(string path, int w, int h, ImageFormat format)
    {
        using var bmp = new Bitmap(w, h);
        using (var g = Graphics.FromImage(bmp)) g.Clear(Color.CornflowerBlue);
        bmp.Save(path, format);
        return path;
    }

    [Fact]
    public void FromImages_WritesOnePagePerImage_WithValidXref()
    {
        using var t = new TempTree();
        string png = MakeImage(Path.Combine(t.Root, "a.png"), 40, 20, ImageFormat.Png);
        string jpg = MakeImage(Path.Combine(t.Root, "b.jpg"), 30, 60, ImageFormat.Jpeg);
        string pdf = Path.Combine(t.Root, "out.pdf");

        PdfMaker.FromImages(new[] { png, jpg }, pdf);

        byte[] bytes = File.ReadAllBytes(pdf);
        string text = Encoding.Latin1.GetString(bytes);
        Assert.StartsWith("%PDF-1.4", text);
        Assert.Contains("/Count 2", text);
        Assert.Equal(2, Regex.Matches(text, @"/Subtype /Image").Count);
        Assert.Equal(2, Regex.Matches(text, @"/Filter /DCTDecode").Count);
        Assert.Contains("/MediaBox [0 0 40 20]", text);
        Assert.Contains("/MediaBox [0 0 30 60]", text);
        Assert.EndsWith("%%EOF\n", text);

        // startxref points at the xref table, and every in-use entry at "N 0 obj".
        int startxref = int.Parse(Regex.Match(text, @"startxref\s+(\d+)\s+%%EOF\s*$").Groups[1].Value);
        Assert.Equal("xref", text.Substring(startxref, 4));
        var header = Regex.Match(text[startxref..], @"^xref\s+0 (\d+)\s+");
        int count = int.Parse(header.Groups[1].Value);
        var rows = Regex.Matches(text[(startxref + header.Length)..], @"(\d{10}) (\d{5}) ([nf])\s?\r?\n");
        Assert.True(rows.Count >= count);
        Assert.Equal("f", rows[0].Groups[3].Value);
        for (int n = 1; n < count; n++)
        {
            Assert.Equal("n", rows[n].Groups[3].Value);
            int offset = int.Parse(rows[n].Groups[1].Value);
            string at = $"{n} 0 obj";
            Assert.Equal(at, text.Substring(offset, at.Length));
        }
        Assert.Contains($"/Size {count}", text);
    }

    [Fact]
    public void FromImages_LargeImage_IsCappedAt1440PointsKeepingAspect()
    {
        using var t = new TempTree();
        string png = MakeImage(Path.Combine(t.Root, "big.png"), 2880, 1000, ImageFormat.Png);
        string pdf = Path.Combine(t.Root, "big.pdf");

        PdfMaker.FromImages(new[] { png }, pdf);

        string text = Encoding.Latin1.GetString(File.ReadAllBytes(pdf));
        Assert.Contains("/MediaBox [0 0 1440 500]", text);
    }

    [Fact]
    public void FromImages_JpegIsEmbeddedAsIs()
    {
        using var t = new TempTree();
        string jpg = MakeImage(Path.Combine(t.Root, "b.jpg"), 30, 60, ImageFormat.Jpeg);
        string pdf = Path.Combine(t.Root, "out.pdf");

        PdfMaker.FromImages(new[] { jpg }, pdf);

        byte[] original = File.ReadAllBytes(jpg);
        byte[] bytes = File.ReadAllBytes(pdf);
        Assert.True(bytes.AsSpan().IndexOf(original) > 0);
        Assert.Contains("/ColorSpace /DeviceRGB", Encoding.Latin1.GetString(bytes));
    }

    [Fact]
    public void FromImages_OutputExists_Throws()
    {
        using var t = new TempTree();
        string png = MakeImage(Path.Combine(t.Root, "a.png"), 4, 4, ImageFormat.Png);
        string pdf = Path.Combine(t.Root, "out.pdf");
        File.WriteAllText(pdf, "precious");

        Assert.Throws<IOException>(() => PdfMaker.FromImages(new[] { png }, pdf));
        Assert.Equal("precious", File.ReadAllText(pdf));
    }
}
