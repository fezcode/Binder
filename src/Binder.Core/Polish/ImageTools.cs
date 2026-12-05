using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace Binder.Core.Polish;

/// <summary>Rotate Left / Rotate Right for image files, in place and in the same format.</summary>
public static class ImageTools
{
    private const int OrientationTag = 0x0112;

    private static readonly HashSet<string> Rotatable = new(StringComparer.OrdinalIgnoreCase)
    {
        ".jpg", ".jpeg", ".png", ".bmp", ".gif", ".tif", ".tiff",
    };

    /// <summary>True for JPEG, PNG, BMP, GIF and TIFF files (by extension).</summary>
    public static bool CanRotate(string path) => Rotatable.Contains(Path.GetExtension(path));

    /// <summary>
    /// Turns the image 90° and saves it over itself (JPEG at quality 95). A JPEG's EXIF orientation is applied
    /// first and then reset, so the picture turns from how it's shown. The new image is written to a temporary
    /// file beside it and swapped in, so a failure never leaves a half-written image.
    /// </summary>
    /// <exception cref="IOException">The file isn't a readable image or couldn't be replaced.</exception>
    /// <exception cref="NotSupportedException">Animated GIFs and multi-page TIFFs (only one frame would survive).</exception>
    public static void Rotate(string path, bool clockwise)
    {
        path = Path.GetFullPath(path);
        string temp = Path.Combine(Path.GetDirectoryName(path)!, $".{Path.GetFileName(path)}.{Guid.NewGuid():N}.binder-tmp");
        try
        {
            // JPEGs turn by their EXIF orientation: the image data is untouched, so nothing is lost however often a
            // photo is turned. Mirrored orientations (rare) and other formats are re-encoded below.
            if (IsJpegPath(path) && JpegOrientation.TryRotate(path, temp, clockwise)) { File.Replace(temp, path, null); return; }
            using (var ms = new MemoryStream(File.ReadAllBytes(path)))
            using (var image = LoadImage(ms, path))
            {
                if (image.FrameDimensionsList.Sum(d => image.GetFrameCount(new FrameDimension(d))) > image.FrameDimensionsList.Length)
                    throw new NotSupportedException($"“{Path.GetFileName(path)}” has several frames or pages; rotating would keep only one.");

                var format = image.RawFormat;
                bool isJpeg = format.Equals(ImageFormat.Jpeg);
                var orientation = isJpeg && image.PropertyIdList.Contains(OrientationTag) ? image.GetPropertyItem(OrientationTag) : null;
                if (orientation?.Value is { Length: >= 2 } v) image.RotateFlip(ForOrientation(BitConverter.ToUInt16(v, 0)));
                image.RotateFlip(clockwise ? RotateFlipType.Rotate90FlipNone : RotateFlipType.Rotate270FlipNone);
                if (orientation is not null)
                {
                    // The pixels are now upright as shown, so the tag must say "as stored".
                    orientation.Type = 3; orientation.Len = 2; orientation.Value = BitConverter.GetBytes((ushort)1);
                    image.SetPropertyItem(orientation);
                }

                if (isJpeg) File.WriteAllBytes(temp, EncodeJpeg(image, 95));
                else image.Save(temp, format);
            }
            File.Replace(temp, path, null);
        }
        catch (Exception e)
        {
            try { File.Delete(temp); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            if (e is ExternalException or UnauthorizedAccessException) throw new IOException($"“{Path.GetFileName(path)}” couldn't be rotated: {e.Message}", e);
            throw;
        }
    }

    private static bool IsJpegPath(string path) => Path.GetExtension(path).ToLowerInvariant() is ".jpg" or ".jpeg";

    private static Image LoadImage(Stream s, string path)
    {
        try { return Image.FromStream(s); }
        catch (ArgumentException e) { throw new IOException($"“{Path.GetFileName(path)}” isn't an image that can be read.", e); }
    }

    /// <summary>The turn that makes an image with this EXIF orientation look upright.</summary>
    private static RotateFlipType ForOrientation(ushort orientation) => orientation switch
    {
        2 => RotateFlipType.RotateNoneFlipX,
        3 => RotateFlipType.Rotate180FlipNone,
        4 => RotateFlipType.RotateNoneFlipY,
        5 => RotateFlipType.Rotate90FlipX,
        6 => RotateFlipType.Rotate90FlipNone,
        7 => RotateFlipType.Rotate270FlipX,
        8 => RotateFlipType.Rotate270FlipNone,
        _ => RotateFlipType.RotateNoneFlipNone,
    };

    /// <summary>The image as JPEG bytes at <paramref name="quality"/> (0–100).</summary>
    internal static byte[] EncodeJpeg(Image image, long quality)
    {
        var codec = ImageCodecInfo.GetImageEncoders().First(c => c.FormatID == ImageFormat.Jpeg.Guid);
        using var parameters = new EncoderParameters(1);
        parameters.Param[0] = new EncoderParameter(Encoder.Quality, quality);
        using var ms = new MemoryStream();
        image.Save(ms, codec, parameters);
        return ms.ToArray();
    }
}
