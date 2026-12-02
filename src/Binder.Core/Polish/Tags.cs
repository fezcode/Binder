namespace Binder.Core.Polish;

public enum TagColor { Red, Orange, Yellow, Green, Blue, Purple, Gray }

/// <summary>
/// Finder-style colour tags, stored in an NTFS alternate data stream (<c>item:Binder.Tags</c>) so they travel
/// with the file on NTFS volumes. Writing never changes the content, the modified date or the read-only flag.
/// </summary>
public static class Tags
{
    private const string Stream = ":Binder.Tags";

    public static IReadOnlyList<TagColor> Read(string path)
    {
        try
        {
            string data = File.ReadAllText(path.TrimEnd('\\') + Stream);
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
}
