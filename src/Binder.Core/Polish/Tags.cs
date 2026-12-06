namespace Binder.Core.Polish;

public enum TagColor { Red, Orange, Yellow, Green, Blue, Purple, Gray }

/// <summary>
/// Finder-style colour tags, stored in an NTFS alternate data stream (<c>item:Binder.Tags</c>) so they travel
/// with the file on NTFS volumes. Writing never changes the content, the modified date or the read-only flag.
/// </summary>
public static class Tags
{
    private const string Stream = ":Binder.Tags";

    /// <summary>Longest tags stream read: all seven colours fit in 50 bytes; a bigger stream is someone else's data.</summary>
    private const int MaxBytes = 256;

    public static IReadOnlyList<TagColor> Read(string path)
    {
        try
        {
            // Opened natively: nearly every file has no tags stream, and File.ReadAllText reported each of those
            // as an exception, once per row shown.
            using var handle = CreateFileW(path.TrimEnd('\\') + Stream, 0x80000000 /* GENERIC_READ */, 0x7 /* share all */, 0,
                3 /* OPEN_EXISTING */, 0x02000000 /* FILE_FLAG_BACKUP_SEMANTICS */, 0);
            if (handle.IsInvalid) return [];
            var buffer = new byte[MaxBytes];
            int n = RandomAccess.Read(handle, buffer, 0);
            string data = System.Text.Encoding.UTF8.GetString(buffer, 0, n).TrimStart('﻿');
            return data.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(s => Enum.TryParse<TagColor>(s, out var c) ? c : (TagColor?)null)
                .OfType<TagColor>().Distinct().ToList();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { return []; }
    }

    /// <returns>False if the tags couldn't be saved (no NTFS streams here, no permission, item gone).</returns>
    public static bool Write(string path, IReadOnlyList<TagColor> tags)
    {
        string item = path.TrimEnd('\\');
        bool isFolder = Directory.Exists(item);
        if (!isFolder && !File.Exists(item)) return false;
        try
        {
            var attributes = File.GetAttributes(item);
            DateTime written = isFolder ? Directory.GetLastWriteTimeUtc(item) : File.GetLastWriteTimeUtc(item);
            bool readOnly = attributes.HasFlag(FileAttributes.ReadOnly);
            if (readOnly) File.SetAttributes(item, attributes & ~FileAttributes.ReadOnly);
            try
            {
                if (tags.Count == 0) File.Delete(item + Stream);
                else File.WriteAllText(item + Stream, string.Join(',', tags.Distinct()));
                if (isFolder) Directory.SetLastWriteTimeUtc(item, written); else File.SetLastWriteTimeUtc(item, written);
            }
            finally
            {
                if (readOnly) File.SetAttributes(item, attributes);
            }
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { return false; }
    }

    /// <summary>Adds the tag if missing, removes it if present.</summary>
    public static bool Toggle(string path, TagColor tag)
    {
        var tags = Read(path).ToList();
        if (!tags.Remove(tag)) tags.Add(tag);
        return Write(path, tags);
    }

    [System.Runtime.InteropServices.DllImport("kernel32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode, SetLastError = true)]
    private static extern Microsoft.Win32.SafeHandles.SafeFileHandle CreateFileW(string name, uint access, uint share, nint security, uint disposition, uint flags, nint template);

}
