namespace Binder.Core.Polish;

/// <summary>
/// Turns JPEGs without touching their image data: only the EXIF orientation tag changes, which every current
/// viewer (Windows Photos and thumbnails, Office, browsers) applies. The tag is patched where it is, or a small
/// EXIF block holding just the orientation is added when the file has no EXIF at all.
/// </summary>
public static class JpegOrientation
{
    private const ushort OrientationTag = 0x0112;

    /// <summary>The EXIF orientation (1–8), or 0 when there is none (shown as stored, like 1).</summary>
    public static int Read(byte[] jpeg) => Find(jpeg) is { ValueAt: >= 0 } at ? ReadShort(jpeg, at.ValueAt, at.LittleEndian) : 0;

    /// <summary>
    /// Writes <paramref name="temp"/> as <paramref name="path"/> turned 90°; false (nothing written) for mirrored
    /// orientations or an EXIF block without an orientation tag, which the caller re-encodes instead.
    /// </summary>
    public static bool TryRotate(string path, string temp, bool clockwise)
    {
        byte[] data;
        try { data = File.ReadAllBytes(path); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
        if (data.Length < 4 || data[0] != 0xFF || data[1] != 0xD8) return false;

        var found = Find(data);
        int current = found is { ValueAt: >= 0 } f ? ReadShort(data, f.ValueAt, f.LittleEndian) : 1;
        int[] cycle = [1, 6, 3, 8]; // each a quarter turn clockwise from the one before
        int index = Array.IndexOf(cycle, current is 0 ? 1 : current);
        if (index < 0) return false; // mirrored (2, 4, 5, 7)
        int next = cycle[(index + (clockwise ? 1 : 3)) % 4];

        byte[] result;
        if (found is { ValueAt: >= 0 } tag)
        {
            result = (byte[])data.Clone();
            WriteShort(result, tag.ValueAt, (ushort)next, tag.LittleEndian);
        }
        else if (found is null)
        {
            // No EXIF: add one after the JFIF header if there is one, otherwise straight after SOI.
            int insertAt = 2;
            if (data.Length > 6 && data[2] == 0xFF && data[3] == 0xE0) insertAt = 4 + ((data[4] << 8) | data[5]);
            byte[] exif = MinimalExif((ushort)next);
            result = [.. data[..insertAt], .. exif, .. data[insertAt..]];
        }
        else return false; // EXIF without an orientation tag: rewriting its directory isn't worth the risk

        try
        {
            using var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write);
            output.Write(result);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    /// <summary>Where the orientation value sits; ValueAt is -1 when there is EXIF but no orientation tag; null without EXIF.</summary>
    private static (int ValueAt, bool LittleEndian)? Find(byte[] d)
    {
        int i = 2;
        while (i + 4 <= d.Length && d[i] == 0xFF)
        {
            byte marker = d[i + 1];
            if (marker is 0xDA or 0xD9) break; // image data starts: no more headers
            int length = (d[i + 2] << 8) | d[i + 3];
            if (length < 2 || i + 2 + length > d.Length) break;
            if (marker == 0xE1 && length >= 16 && d[i + 4] == 'E' && d[i + 5] == 'x' && d[i + 6] == 'i' && d[i + 7] == 'f' && d[i + 8] == 0 && d[i + 9] == 0)
            {
                int tiff = i + 10, end = i + 2 + length;
                bool little = d[tiff] == 'I';
                int ifd = tiff + (int)ReadInt(d, tiff + 4, little);
                if (ifd + 2 > end) return (-1, little);
                int count = ReadShort(d, ifd, little);
                for (int n = 0; n < count; n++)
                {
                    int entry = ifd + 2 + n * 12;
                    if (entry + 12 > end) break;
                    if (ReadShort(d, entry, little) == OrientationTag && ReadShort(d, entry + 2, little) == 3) return (entry + 8, little);
                }
                return (-1, little);
            }
            i += 2 + length;
        }
        return null;
    }

    /// <summary>APP1 "Exif" with a little-endian TIFF header and one IFD entry: the orientation.</summary>
    private static byte[] MinimalExif(ushort orientation)
    {
        var b = new List<byte> { 0xFF, 0xE1, 0, 34, (byte)'E', (byte)'x', (byte)'i', (byte)'f', 0, 0 };
        b.AddRange([(byte)'I', (byte)'I', 42, 0, 8, 0, 0, 0]);                 // TIFF header, IFD at 8
        b.AddRange([1, 0]);                                                    // one entry
        b.AddRange([0x12, 0x01, 3, 0, 1, 0, 0, 0, (byte)orientation, 0, 0, 0]); // orientation, SHORT, 1 value
        b.AddRange([0, 0, 0, 0]);                                              // no next IFD
        return [.. b];
    }

    private static int ReadShort(byte[] d, int at, bool little) => little ? d[at] | (d[at + 1] << 8) : (d[at] << 8) | d[at + 1];

    private static uint ReadInt(byte[] d, int at, bool little) => little
        ? (uint)(d[at] | (d[at + 1] << 8) | (d[at + 2] << 16) | (d[at + 3] << 24))
        : (uint)((d[at] << 24) | (d[at + 1] << 16) | (d[at + 2] << 8) | d[at + 3]);

    private static void WriteShort(byte[] d, int at, ushort value, bool little)
    {
        if (little) { d[at] = (byte)value; d[at + 1] = (byte)(value >> 8); }
        else { d[at] = (byte)(value >> 8); d[at + 1] = (byte)value; }
    }
}
