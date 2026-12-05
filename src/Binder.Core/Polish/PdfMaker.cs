using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;

namespace Binder.Core.Polish;

/// <summary>Create PDF from images: one page per image, written by hand as a plain PDF 1.4.</summary>
public static class PdfMaker
{
    /// <summary>The longest page side, in points (20 inches).</summary>
    private const double MaxSide = 1440;

    private sealed record JpegImage(byte[] Data, int Width, int Height, int Components);

    /// <summary>
    /// Writes <paramref name="outputPdf"/> with one page per image, each page the image's size at 72 dpi
    /// (scaled down so the longer side is at most 1440 pt). JPEGs are embedded unchanged; PNG, BMP, GIF and
    /// TIFF are converted to JPEG first.
    /// </summary>
    /// <exception cref="IOException"><paramref name="outputPdf"/> already exists, or an image couldn't be read.</exception>
    public static void FromImages(IReadOnlyList<string> imagePaths, string outputPdf)
    {
        if (imagePaths.Count == 0) throw new ArgumentException("No images.", nameof(imagePaths));
        if (Path.Exists(outputPdf)) throw new IOException($"“{Path.GetFileName(outputPdf)}” already exists.");

        // Read every image before creating the file, so an unreadable one leaves nothing behind.
        var images = imagePaths.Select(LoadAsJpeg).ToList();

        // CreateNew: a file that appeared since the check above is never replaced (or deleted below).
        using var fs = new FileStream(outputPdf, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        try
        {
            Write(fs, images);
        }
        catch
        {
            fs.Dispose();
            try { File.Delete(outputPdf); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            throw;
        }
    }

    private static void Write(Stream s, List<JpegImage> images)
    {
        int objectCount = 2 + images.Count * 3;
        var offsets = new long[objectCount + 1];

        void Ascii(string text) { var b = Encoding.ASCII.GetBytes(text); s.Write(b, 0, b.Length); }
        void Begin(int n) { offsets[n] = s.Position; Ascii($"{n} 0 obj\n"); }

        Ascii("%PDF-1.4\n");
        s.Write([(byte)'%', 0xE2, 0xE3, 0xCF, 0xD3, (byte)'\n']); // marks the file as binary

        Begin(1);
        Ascii("<< /Type /Catalog /Pages 2 0 R >>\nendobj\n");

        Begin(2);
        var kids = string.Join(" ", Enumerable.Range(0, images.Count).Select(i => $"{3 + i * 3} 0 R"));
        Ascii($"<< /Type /Pages /Kids [{kids}] /Count {images.Count} >>\nendobj\n");

        for (int i = 0; i < images.Count; i++)
        {
            var img = images[i];
            int page = 3 + i * 3, xobject = page + 1, content = page + 2;
            double scale = Math.Min(1, MaxSide / Math.Max(img.Width, img.Height));
            string w = Num(img.Width * scale), h = Num(img.Height * scale);

            Begin(page);
            Ascii($"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 {w} {h}] " +
                  $"/Resources << /XObject << /Im0 {xobject} 0 R >> >> /Contents {content} 0 R >>\nendobj\n");

            Begin(xobject);
            string colour = img.Components switch
            {
                1 => "/ColorSpace /DeviceGray",
                // Adobe CMYK JPEGs store inverted values.
                4 => "/ColorSpace /DeviceCMYK /Decode [1 0 1 0 1 0 1 0]",
                _ => "/ColorSpace /DeviceRGB",
            };
            Ascii($"<< /Type /XObject /Subtype /Image /Width {img.Width} /Height {img.Height} {colour} " +
                  $"/BitsPerComponent 8 /Filter /DCTDecode /Length {img.Data.Length} >>\nstream\n");
            s.Write(img.Data);
            Ascii("\nendstream\nendobj\n");

            byte[] draw = Encoding.ASCII.GetBytes($"q {w} 0 0 {h} 0 0 cm /Im0 Do Q");
            Begin(content);
            Ascii($"<< /Length {draw.Length} >>\nstream\n");
            s.Write(draw);
            Ascii("\nendstream\nendobj\n");
        }

        long xref = s.Position;
        var table = new StringBuilder($"xref\n0 {objectCount + 1}\n0000000000 65535 f \n");
        for (int n = 1; n <= objectCount; n++) table.Append(CultureInfo.InvariantCulture, $"{offsets[n]:D10} 00000 n \n");
        table.Append(CultureInfo.InvariantCulture, $"trailer\n<< /Size {objectCount + 1} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n");
        Ascii(table.ToString());
    }

    private static string Num(double v) => Math.Round(v, 2).ToString("0.##", CultureInfo.InvariantCulture);

    private static JpegImage LoadAsJpeg(string path)
    {
        byte[] data = File.ReadAllBytes(path);
        // An upright JPEG goes in unchanged. One with an EXIF orientation (phone photos) is turned upright
        // first, or the page would show it sideways.
        if (data.Length > 3 && data[0] == 0xFF && data[1] == 0xD8 && data[2] == 0xFF && ReadSof(data) is { } sof && Orientation(data) <= 1)
            return new JpegImage(data, sof.Width, sof.Height, sof.Components);

        try
        {
            using var ms = new MemoryStream(data);
            using var source = Image.FromStream(ms);
            if (source.PropertyIdList.Contains(0x0112) && UprightFlip(source.GetPropertyItem(0x0112)!.Value) is { } flip)
                source.RotateFlip(flip);
            // Flatten onto white: JPEG has no transparency.
            using var bmp = new Bitmap(source.Width, source.Height, PixelFormat.Format24bppRgb);
            using (var g = Graphics.FromImage(bmp))
            {
                g.Clear(Color.White);
                g.InterpolationMode = InterpolationMode.NearestNeighbor;
                g.DrawImage(source, new Rectangle(0, 0, bmp.Width, bmp.Height));
            }
            byte[] jpeg = ImageTools.EncodeJpeg(bmp, 90);
            return new JpegImage(jpeg, bmp.Width, bmp.Height, 3);
        }
        catch (Exception e) when (e is ArgumentException or ExternalException)
        {
            throw new IOException($"“{Path.GetFileName(path)}” isn't an image that can be read.", e);
        }
    }

    /// <summary>The EXIF orientation (1–8), or 0 when there is none or it can't be read.</summary>
    private static int Orientation(byte[] data)
    {
        try
        {
            using var ms = new MemoryStream(data);
            using var image = Image.FromStream(ms, useEmbeddedColorManagement: false, validateImageData: false);
            if (!image.PropertyIdList.Contains(0x0112) || image.GetPropertyItem(0x0112)?.Value is not { Length: >= 2 } v) return 0;
            return BitConverter.ToUInt16(v, 0);
        }
        catch (Exception e) when (e is ArgumentException or ExternalException) { return 0; }
    }

    /// <summary>What turns a picture with this EXIF orientation upright; null when it already is.</summary>
    private static RotateFlipType? UprightFlip(byte[]? value) => value is { Length: >= 2 } ? BitConverter.ToUInt16(value, 0) switch
    {
        2 => RotateFlipType.RotateNoneFlipX,
        3 => RotateFlipType.Rotate180FlipNone,
        4 => RotateFlipType.Rotate180FlipX,
        5 => RotateFlipType.Rotate90FlipX,
        6 => RotateFlipType.Rotate90FlipNone,
        7 => RotateFlipType.Rotate270FlipX,
        8 => RotateFlipType.Rotate270FlipNone,
        _ => null,
    } : null;

    /// <summary>Width, height and colour components from a JPEG's start-of-frame marker.</summary>
    internal static (int Width, int Height, int Components)? ReadSof(byte[] d)
    {
        int i = 2;
        while (i + 3 < d.Length)
        {
            if (d[i] != 0xFF) return null;
            byte marker = d[i + 1];
            if (marker == 0xFF) { i++; continue; } // fill byte
            if (marker is 0x01 or (>= 0xD0 and <= 0xD7)) { i += 2; continue; } // no length
            if (marker is 0xD9 or 0xDA) return null; // end of image / start of scan before any frame
            int length = (d[i + 2] << 8) | d[i + 3];
            bool isSof = marker is >= 0xC0 and <= 0xCF && marker is not (0xC4 or 0xC8 or 0xCC);
            if (isSof && i + 9 < d.Length)
            {
                int height = (d[i + 5] << 8) | d[i + 6];
                int width = (d[i + 7] << 8) | d[i + 8];
                int components = d[i + 9];
                return width > 0 && height > 0 ? (width, height, components) : null;
            }
            i += 2 + length;
        }
        return null;
    }
}
