using System.Text;

namespace Binder.Core.Polish;

/// <summary>The start of a text file for previews (the first <c>maxBytes</c>); null for binary data.</summary>
public static class TextPreview
{
    private const int MaxBytes = 65_536;

    public static string? Read(string path, int maxBytes = MaxBytes)
    {
        if (CloudFiles.IsOnlineOnly(path)) return null; // reading would download it
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var buffer = new byte[Math.Min(maxBytes, stream.Length)];
            int read = stream.ReadAtLeast(buffer, buffer.Length, throwOnEndOfStream: false);
            var span = buffer.AsSpan(0, read);

            Encoding encoding = new UTF8Encoding(false);
            int skip = 0;
            if (span.StartsWith(new byte[] { 0xEF, 0xBB, 0xBF })) skip = 3;
            else if (span.StartsWith(new byte[] { 0xFF, 0xFE })) { encoding = Encoding.Unicode; skip = 2; }
            else if (span.StartsWith(new byte[] { 0xFE, 0xFF })) { encoding = Encoding.BigEndianUnicode; skip = 2; }
            // Without a UTF-16 BOM, NUL bytes near the start mean binary data.
            else if (span[..Math.Min(4096, span.Length)].Contains((byte)0)) return null;

            string text = encoding.GetString(span[skip..]);
            return text.Length > maxBytes ? text[..maxBytes] : text;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { return null; }
    }
}
