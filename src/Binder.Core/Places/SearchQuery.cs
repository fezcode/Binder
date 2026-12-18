using System.Globalization;
using System.Text;

namespace Binder.Core.Places;

/// <summary>
/// What the user typed into the search box, split into free text and filters.
/// Syntax (keys are case-insensitive, values may be quoted):
/// <c>kind:</c>/<c>ext:</c>/<c>type:</c> (folder, file, document, image, video, music, archive, text, pdf, or an extension),
/// <c>date:</c>/<c>modified:</c> (today, yesterday, thisweek, lastweek, thismonth, thisyear, lastyear, 2024-05-01,
/// &gt;date, &lt;date, &gt;=date, &lt;=date, date..date),
/// <c>size:</c> (&gt;10MB, &lt;500KB, 10MB..1GB, empty, tiny, small, medium, large, huge) and
/// <c>content:</c>/<c>contains:</c> (also search file contents). Anything else, including malformed values, is plain text.
/// </summary>
/// <param name="Text">The free text, words joined by single spaces (a quoted phrase is kept as typed).</param>
/// <param name="Extensions">Lower-case extensions without the dot; an item matches if it has any of them.</param>
/// <param name="FoldersOnly"><c>kind:folder</c>. With extensions too, folders OR those files match.</param>
/// <param name="FilesOnly"><c>kind:file</c>.</param>
/// <param name="ModifiedAfter">Inclusive lower bound on the local last-write time.</param>
/// <param name="ModifiedBefore">Exclusive upper bound on the local last-write time.</param>
/// <param name="MinSize">Inclusive minimum size in bytes (files only).</param>
/// <param name="MaxSize">Inclusive maximum size in bytes (files only).</param>
/// <param name="Contents">Also match files whose contents contain <see cref="Text"/>.</param>
public sealed record SearchQuery(
    string Text,
    IReadOnlyList<string> Extensions,
    bool FoldersOnly,
    bool FilesOnly,
    DateTime? ModifiedAfter,
    DateTime? ModifiedBefore,
    long? MinSize,
    long? MaxSize,
    bool Contents)
{
    private const long KB = 1024, MB = KB * 1024, GB = MB * 1024, TB = GB * 1024;

    public static readonly IReadOnlyDictionary<string, string[]> Categories = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)
    {
        ["document"] = ["doc", "docx", "odt", "rtf", "pdf", "xls", "xlsx", "ods", "ppt", "pptx", "odp", "txt", "md"],
        ["image"] = ["jpg", "jpeg", "png", "gif", "bmp", "tif", "tiff", "webp", "heic", "svg", "raw", "cr2", "nef"],
        ["video"] = ["mp4", "mkv", "mov", "avi", "wmv", "webm", "m4v"],
        ["music"] = ["mp3", "wav", "flac", "aac", "m4a", "ogg", "wma"],
        ["archive"] = ["zip", "7z", "rar", "tar", "gz", "tgz", "bz2", "xz"],
        ["text"] = ["txt", "md", "log", "csv", "json", "xml", "yml", "yaml", "ini", "cfg"],
        ["pdf"] = ["pdf"],
    };

    private static readonly Dictionary<string, string> CategoryAliases = new(StringComparer.OrdinalIgnoreCase)
    {
        ["document"] = "document", ["documents"] = "document", ["doc"] = "document",
        ["image"] = "image", ["images"] = "image", ["picture"] = "image", ["pictures"] = "image", ["photo"] = "image", ["photos"] = "image",
        ["video"] = "video", ["videos"] = "video", ["movie"] = "video", ["movies"] = "video",
        ["music"] = "music", ["audio"] = "music", ["song"] = "music", ["songs"] = "music",
        ["archive"] = "archive", ["archives"] = "archive", ["compressed"] = "archive",
        ["text"] = "text", ["pdf"] = "pdf",
    };

    public static SearchQuery Empty { get; } = new("", [], false, false, null, null, null, null, false);

    /// <summary>True when any kind, date or size filter is set (free text and <see cref="Contents"/> are not filters).</summary>
    public bool HasFilters =>
        Extensions.Count > 0 || FoldersOnly || FilesOnly || ModifiedAfter is not null || ModifiedBefore is not null || MinSize is not null || MaxSize is not null;

    /// <summary>Whether the item passes the kind, date and size filters. The text is not checked.</summary>
    public bool Matches(FileSystemInfo info)
    {
        bool isFolder = info is DirectoryInfo || (info.Attributes & FileAttributes.Directory) != 0;
        if (FilesOnly && isFolder) return false;
        if (FoldersOnly || Extensions.Count > 0)
        {
            bool kindOk = (FoldersOnly && isFolder) || (!isFolder && Extensions.Count > 0 && HasExtension(info.Name));
            if (!kindOk) return false;
        }
        if (ModifiedAfter is not null || ModifiedBefore is not null)
        {
            var modified = info.LastWriteTime;
            if (modified < ModifiedAfter || modified >= ModifiedBefore) return false;
        }
        if (MinSize is not null || MaxSize is not null)
        {
            if (isFolder || info is not FileInfo file) return false;
            long length = file.Length;
            if (length < MinSize || length > MaxSize) return false;
        }
        return true;
    }

    /// <summary>The same filters for an item known only by its listing (a server's): name, folder or not, local time, size.</summary>
    public bool Matches(string name, bool isFolder, DateTime modifiedLocal, long size)
    {
        if (FilesOnly && isFolder) return false;
        if ((FoldersOnly || Extensions.Count > 0) && !((FoldersOnly && isFolder) || (!isFolder && Extensions.Count > 0 && HasExtension(name)))) return false;
        if ((ModifiedAfter is not null || ModifiedBefore is not null) && (modifiedLocal < ModifiedAfter || modifiedLocal >= ModifiedBefore)) return false;
        if ((MinSize is not null || MaxSize is not null) && (isFolder || size < MinSize || size > MaxSize)) return false;
        return true;
    }

    private bool HasExtension(string name)
    {
        string ext = Path.GetExtension(name);
        if (ext.Length < 2) return false;
        ext = ext[1..];
        foreach (var e in Extensions)
            if (string.Equals(e, ext, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    // ---- parsing ----------------------------------------------------------------------------------------

    /// <param name="now">The local time "today", "thisweek" and so on are relative to.</param>
    public static SearchQuery Parse(string input, DateTime now)
    {
        var text = new List<string>();
        var extensions = new List<string>();
        bool foldersOnly = false, filesOnly = false, contents = false;
        DateTime? after = null, before = null;
        long? minSize = null, maxSize = null;

        foreach (var token in Tokenize(input ?? ""))
        {
            if (token.Phrase)
            {
                if (token.Value.Length > 0) text.Add(token.Value);
                continue;
            }
            bool handled = false;
            if (token.Key is { } key && token.Value.Length > 0)
            {
                switch (key.ToLowerInvariant())
                {
                    case "kind" or "ext" or "type":
                        handled = ParseKind(token.Value, extensions, ref foldersOnly, ref filesOnly);
                        break;
                    case "date" or "modified":
                        if (ParseDate(token.Value, now) is { } range) { (after, before) = range; handled = true; }
                        break;
                    case "size":
                        if (ParseSize(token.Value) is { } size) { (minSize, maxSize) = size; handled = true; }
                        break;
                    case "content" or "contains":
                        contents = true;
                        text.Add(token.Value);
                        handled = true;
                        break;
                }
            }
            if (!handled) text.Add(token.Raw);
        }

        return new SearchQuery(string.Join(' ', text), extensions.Distinct().ToArray(), foldersOnly, filesOnly, after, before, minSize, maxSize, contents);
    }

    /// <param name="Raw">What the token adds to the text if it isn't a filter (a key:value as typed, otherwise unquoted).</param>
    /// <param name="Phrase">A whole quoted phrase: always plain text.</param>
    private readonly record struct Token(string Raw, string? Key, string Value, bool Phrase);

    private static IEnumerable<Token> Tokenize(string input)
    {
        int i = 0;
        while (i < input.Length)
        {
            while (i < input.Length && char.IsWhiteSpace(input[i])) i++;
            if (i >= input.Length) yield break;

            if (input[i] == '"')
            {
                int end = input.IndexOf('"', i + 1);
                if (end < 0) end = input.Length;
                yield return new Token(input[(i + 1)..end], null, input[(i + 1)..end], Phrase: true);
                i = Math.Min(end + 1, input.Length);
                continue;
            }

            // A word, possibly with a quoted part (key:"two words") that may contain spaces.
            var raw = new StringBuilder();
            var unquoted = new StringBuilder();
            while (i < input.Length && !char.IsWhiteSpace(input[i]))
            {
                if (input[i] == '"')
                {
                    int end = input.IndexOf('"', i + 1);
                    if (end < 0) end = input.Length;
                    raw.Append(input, i, Math.Min(end + 1, input.Length) - i);
                    unquoted.Append(input, i + 1, end - i - 1);
                    i = Math.Min(end + 1, input.Length);
                    continue;
                }
                raw.Append(input[i]);
                unquoted.Append(input[i]);
                i++;
            }

            string word = raw.ToString();
            int colon = word.IndexOf(':');
            if (colon > 0 && word[..colon].All(char.IsAsciiLetter))
            {
                // The value is everything after the colon with its quotes removed.
                string plain = unquoted.ToString();
                int plainColon = plain.IndexOf(':');
                yield return new Token(word, word[..colon], plain[(plainColon + 1)..], Phrase: false);
            }
            else yield return new Token(unquoted.ToString(), null, unquoted.ToString(), Phrase: false);
        }
    }

    private static bool ParseKind(string value, List<string> extensions, ref bool foldersOnly, ref bool filesOnly)
    {
        string v = value.Trim();
        switch (v.ToLowerInvariant())
        {
            case "folder" or "folders" or "directory" or "dir":
                foldersOnly = true;
                return true;
            case "file" or "files":
                filesOnly = true;
                return true;
        }
        if (CategoryAliases.TryGetValue(v, out var category))
        {
            extensions.AddRange(Categories[category]);
            return true;
        }
        if (v.StartsWith('.')) v = v[1..];
        if (v.Length is 0 or > 16 || !v.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-')) return false;
        extensions.Add(v.ToLowerInvariant());
        return true;
    }

    // ---- date -------------------------------------------------------------------------------------------

    private static (DateTime? After, DateTime? Before)? ParseDate(string value, DateTime now)
    {
        string v = value.Trim();
        DateTime today = now.Date;
        switch (v.ToLowerInvariant())
        {
            case "today": return (today, today.AddDays(1));
            case "yesterday": return (today.AddDays(-1), today);
            case "thisweek":
            {
                var monday = Monday(today);
                return (monday, monday.AddDays(7));
            }
            case "lastweek":
            {
                var monday = Monday(today);
                return (monday.AddDays(-7), monday);
            }
            case "thismonth":
            {
                var first = new DateTime(today.Year, today.Month, 1);
                return (first, first.AddMonths(1));
            }
            case "thisyear": return (new DateTime(today.Year, 1, 1), new DateTime(today.Year + 1, 1, 1));
            case "lastyear": return (new DateTime(today.Year - 1, 1, 1), new DateTime(today.Year, 1, 1));
        }

        int range = v.IndexOf("..", StringComparison.Ordinal);
        if (range >= 0)
        {
            if (Day(v[..range]) is not { } from || Day(v[(range + 2)..]) is not { } to || to < from) return null;
            return (from, to.AddDays(1));
        }
        if (v.StartsWith(">=")) return Day(v[2..]) is { } d1 ? (d1, null) : null;
        if (v.StartsWith("<=")) return Day(v[2..]) is { } d2 ? (null, d2.AddDays(1)) : null;
        if (v.StartsWith('>')) return Day(v[1..]) is { } d3 ? (d3.AddDays(1), null) : null;
        if (v.StartsWith('<')) return Day(v[1..]) is { } d4 ? (null, d4) : null;
        return Day(v) is { } day ? (day, day.AddDays(1)) : null;
    }

    private static DateTime Monday(DateTime day) => day.AddDays(-(((int)day.DayOfWeek + 6) % 7));

    private static DateTime? Day(string s) =>
        DateTime.TryParseExact(s.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null;

    // ---- size -------------------------------------------------------------------------------------------

    private static (long? Min, long? Max)? ParseSize(string value)
    {
        string v = value.Trim();
        switch (v.ToLowerInvariant())
        {
            case "empty": return (0, 0);
            case "tiny": return (null, 16 * KB - 1);
            case "small": return (16 * KB, MB - 1);
            case "medium": return (MB, 128 * MB - 1);
            case "large": return (128 * MB, GB - 1);
            case "huge": return (GB, null);
        }

        int range = v.IndexOf("..", StringComparison.Ordinal);
        if (range >= 0)
        {
            if (Bytes(v[..range]) is not { } from || Bytes(v[(range + 2)..]) is not { } to || to < from) return null;
            return (from, to);
        }
        if (v.StartsWith(">=")) return Bytes(v[2..]) is { } b1 ? (b1, null) : null;
        if (v.StartsWith("<=")) return Bytes(v[2..]) is { } b2 ? (null, b2) : null;
        if (v.StartsWith('>')) return Bytes(v[1..]) is { } b3 && b3 < long.MaxValue ? (b3 + 1, null) : null;
        if (v.StartsWith('<')) return Bytes(v[1..]) is { } b4 && b4 > 0 ? (null, b4 - 1) : null;
        return Bytes(v) is { } exact ? (exact, exact) : null;
    }

    /// <summary>"10", "500KB", "1.5 GB" (1024-based) to bytes; null if malformed, negative or too large.</summary>
    private static long? Bytes(string s)
    {
        s = s.Trim();
        int split = 0;
        while (split < s.Length && (char.IsAsciiDigit(s[split]) || s[split] == '.')) split++;
        if (split == 0) return null;
        string number = s[..split], unit = s[split..].Trim().ToUpperInvariant();
        long multiplier = unit switch
        {
            "" or "B" => 1,
            "KB" or "K" => KB,
            "MB" or "M" => MB,
            "GB" or "G" => GB,
            "TB" or "T" => TB,
            _ => 0,
        };
        if (multiplier == 0) return null;
        if (!decimal.TryParse(number, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var n)) return null;
        decimal bytes = n * multiplier;
        if (bytes >= long.MaxValue) return null;
        return (long)decimal.Floor(bytes);
    }
}
