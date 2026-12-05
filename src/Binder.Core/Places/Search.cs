using System.Data.OleDb;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading.Channels;
using Binder.Core.Model;
using Binder.Core.Polish;
using Binder.Core.Shell;

namespace Binder.Core.Places;

/// <param name="Source">"index" (Windows Search) or "scan" (Binder's own filename scan).</param>
public sealed record SearchBatch(IReadOnlyList<FileEntry> Hits, bool Done, string Source);

/// <summary>
/// Finds items below a folder that match a <see cref="SearchQuery"/>: the name contains its text (or, with
/// <c>content:</c>, the file's contents do) and the kind/date/size filters pass. Uses the Windows Search index when
/// the folder is indexed, then scans breadth-first for anything the index didn't report. Results arrive in batches;
/// cancel to stop.
/// </summary>
public static class FileSearch
{
    private const int BatchSize = 200;
    private static readonly TimeSpan FlushEvery = TimeSpan.FromMilliseconds(300);
    private static readonly KindProvider Kinds = new();
    private const string Connection = "Provider=Search.CollatorDSO;Extended Properties=\"Application=Windows\"";

    /// <summary>Files larger than this are not read by the content scan.</summary>
    public const long MaxContentScanBytes = 10 * 1024 * 1024;

    /// <summary>Extensions whose files the content scan reads (unindexed folders only).</summary>
    public static readonly IReadOnlySet<string> TextExtensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "txt", "text", "md", "markdown", "rst", "log", "csv", "tsv", "json", "jsonc", "xml", "yml", "yaml", "ini", "cfg",
        "conf", "config", "toml", "properties", "env", "piml", "tex",
        "cs", "csx", "vb", "fs", "fsx", "xaml", "csproj", "vbproj", "fsproj", "props", "targets", "sln", "resx",
        "js", "mjs", "cjs", "jsx", "ts", "tsx", "vue", "svelte", "py", "pyw", "rb", "go", "rs", "java", "kt", "kts",
        "scala", "groovy", "gradle", "swift", "dart", "lua", "pl", "pm", "php", "r", "m", "mm",
        "c", "cc", "cpp", "cxx", "h", "hh", "hpp", "hxx", "inl", "asm",
        "html", "htm", "xhtml", "css", "scss", "sass", "less", "svg",
        "ps1", "psm1", "psd1", "bat", "cmd", "sh", "bash", "zsh", "fish", "sql", "reg", "gitignore", "gitattributes",
        "editorconfig", "dockerfile", "makefile", "cmake", "srt", "vtt",
    };

    /// <summary>Parses <paramref name="query"/> with <see cref="SearchQuery.Parse"/> (relative to now) and searches.</summary>
    public static async IAsyncEnumerable<SearchBatch> RunAsync(string folder, string query, bool showHidden, [EnumeratorCancellation] CancellationToken ct)
    {
        await foreach (var batch in RunAsync(folder, SearchQuery.Parse(query, DateTime.Now), showHidden, ct)) yield return batch;
    }

    public static async IAsyncEnumerable<SearchBatch> RunAsync(string folder, SearchQuery query, bool showHidden, [EnumeratorCancellation] CancellationToken ct)
    {
        var channel = Channel.CreateUnbounded<SearchBatch>(new UnboundedChannelOptions { SingleReader = true });
        var producer = Task.Run(() =>
        {
            try
            {
                // Index hits arrive first; the scan then finds what the index doesn't cover (excluded subfolders,
                // results past its cap), skipping anything already reported. When the index answered, it is trusted
                // for contents: the scan then matches names only rather than re-reading every indexed file.
                var reported = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                bool indexed = IndexSearch(folder, query, showHidden, channel.Writer, reported, ct);
                Scan(folder, query, readContents: query.Contents && !indexed, showHidden, channel.Writer, reported, ct);
                channel.Writer.TryComplete();
            }
            catch (Exception e) { channel.Writer.TryComplete(e); }
        }, ct);

        await foreach (var batch in channel.Reader.ReadAllAsync(ct)) yield return batch;
        await producer;
    }

    /// <summary>Whether Windows Search indexes this folder (it returns results for it).</summary>
    public static bool IsIndexed(string folder)
    {
        try
        {
            using var conn = new OleDbConnection(Connection);
            conn.Open();
            using var cmd = new OleDbCommand($"SELECT TOP 1 System.ItemPathDisplay FROM SystemIndex WHERE SCOPE='{Scope(folder)}'", conn);
            using var reader = cmd.ExecuteReader();
            return reader is not null && reader.Read();
        }
        catch (Exception e) when (e is OleDbException or InvalidOperationException or System.Runtime.InteropServices.COMException) { return false; }
    }

    // ---- Windows Search ---------------------------------------------------------------------------------

    /// <returns>False if the index can't answer for this folder (not indexed, service off): scan instead.</returns>
    private static bool IndexSearch(string folder, SearchQuery query, bool showHidden, ChannelWriter<SearchBatch> output, HashSet<string> reported, CancellationToken ct)
    {
        if (!IsIndexed(folder)) return false;
        var batch = new List<FileEntry>();
        try
        {
            using var conn = new OleDbConnection(Connection);
            conn.Open();
            using var cmd = new OleDbCommand(BuildIndexSql(folder, query), conn);
            using var reader = cmd.ExecuteReader();
            var flushed = Stopwatch.StartNew();
            while (reader is not null && reader.Read())
            {
                ct.ThrowIfCancellationRequested();
                // The filters are checked again on disk: the index can lag behind, and it stores sizes and dates
                // a little differently from the file system.
                if (reader.GetValue(0) is string url && PathFromIndexUrl(url) is { } path && Info(path) is { } info && (showHidden || (info.Attributes & (FileAttributes.Hidden | FileAttributes.System)) == 0)
                    && query.Matches(info) && reported.Add(info.FullName))
                    batch.Add(Entry(info, info is DirectoryInfo));
                Flush(batch, flushed, output, "index", done: false);
            }
            if (batch.Count > 0) output.TryWrite(new SearchBatch(batch.ToList(), false, "index"));
            return true;
        }
        catch (Exception e) when (e is OleDbException or InvalidOperationException)
        {
            if (batch.Count > 0) output.TryWrite(new SearchBatch(batch.ToList(), false, "index")); // keep what was found
            return false;
        }
    }

    /// <summary>
    /// The Windows Search SQL for a query below <paramref name="folder"/>. Every piece of user text ends up inside a
    /// single-quoted literal with its quotes doubled, so it can't change the statement.
    /// </summary>
    internal static string BuildIndexSql(string folder, SearchQuery query, int top = 5000)
    {
        var where = new List<string> { $"SCOPE='{Scope(folder)}'" };

        if (query.Text.Length > 0)
        {
            string name = $"System.FileName LIKE '%{EscapeLike(query.Text)}%'";
            string? phrase = query.Contents ? ContainsPhrase(query.Text) : null;
            where.Add(phrase is null ? name : $"({name} OR CONTAINS(*, '\"{phrase}\"'))");
        }

        var kinds = new List<string>();
        if (query.FoldersOnly) kinds.Add("System.ItemType = 'Directory'");
        foreach (var ext in query.Extensions) kinds.Add($"System.FileExtension = '.{Literal(ext)}'");
        if (kinds.Count == 1) where.Add(kinds[0]);
        else if (kinds.Count > 1) where.Add("(" + string.Join(" OR ", kinds) + ")");
        if (query.FilesOnly) where.Add("System.ItemType <> 'Directory'");

        // The index keeps dates in UTC.
        if (query.ModifiedAfter is { } after) where.Add($"System.DateModified >= '{IndexDate(after)}'");
        if (query.ModifiedBefore is { } before) where.Add($"System.DateModified < '{IndexDate(before)}'");
        if (query.MinSize is { } min) where.Add($"System.Size >= {min.ToString(CultureInfo.InvariantCulture)}");
        if (query.MaxSize is { } max) where.Add($"System.Size <= {max.ToString(CultureInfo.InvariantCulture)}");

        // System.ItemUrl, not System.ItemPathDisplay: the display path is localized ("C:\Kullanıcılar\…") and
        // doesn't exist on disk.
        return $"SELECT TOP {top} System.ItemUrl FROM SystemIndex WHERE " + string.Join(" AND ", where);
    }

    /// <summary>"file:C:/a/b.txt" or "file://server/share/x" to a file system path; null for non-file URLs.</summary>
    internal static string? PathFromIndexUrl(string url)
    {
        if (!url.StartsWith("file:", StringComparison.OrdinalIgnoreCase) || url.Length <= 5) return null;
        return url[5..].Replace('/', '\\');
    }

    private static string Scope(string folder) => "file:" + Literal(folder.Replace('\\', '/').TrimEnd('/'));

    private static string Literal(string s) => s.Replace("'", "''");

    private static string IndexDate(DateTime local) =>
        local.ToUniversalTime().ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);

    // Windows Search LIKE: wrap wildcard characters in brackets so the user's text matches literally.
    private static string EscapeLike(string q) =>
        Literal(q).Replace("[", "[[]").Replace("%", "[%]").Replace("_", "[_]");

    /// <summary>The text as a CONTAINS phrase: no double quotes or wildcards; null if nothing searchable is left.</summary>
    private static string? ContainsPhrase(string text)
    {
        string phrase = string.Join(' ', text.Replace("\"", "").Replace('*', ' ').Split(' ', StringSplitOptions.RemoveEmptyEntries));
        return phrase.Any(char.IsLetterOrDigit) ? Literal(phrase) : null;
    }

    // ---- scan -------------------------------------------------------------------------------------------

    /// <summary>A junction or symbolic link (cloud placeholders are reparse points too, but not links).</summary>
    internal static bool IsLink(FileSystemInfo info)
    {
        if ((info.Attributes & FileAttributes.ReparsePoint) == 0) return false;
        try { return info.LinkTarget is not null; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return true; } // unknown: don't enter
    }

    private static void Scan(string folder, SearchQuery query, bool readContents, bool showHidden, ChannelWriter<SearchBatch> output, HashSet<string> reported, CancellationToken ct)
    {
        var options = new EnumerationOptions
        {
            IgnoreInaccessible = true,
            // Reparse points are listed (OneDrive placeholders are reparse points); only links aren't entered, below.
            AttributesToSkip = showHidden ? 0 : FileAttributes.Hidden | FileAttributes.System,
        };
        string text = query.Text;
        var batch = new List<FileEntry>();
        var flushed = Stopwatch.StartNew();
        var pending = new Queue<DirectoryInfo>();
        pending.Enqueue(new DirectoryInfo(folder));
        while (pending.Count > 0)
        {
            ct.ThrowIfCancellationRequested();
            var dir = pending.Dequeue();
            IEnumerable<FileSystemInfo> children;
            try { children = dir.EnumerateFileSystemInfos("*", options); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { continue; }
            try
            {
                foreach (var child in children)
                {
                    ct.ThrowIfCancellationRequested();
                    bool isFolder = (child.Attributes & FileAttributes.Directory) != 0;
                    // Junctions and symlinks aren't entered, so a scan can't loop or wander off the tree.
                    if (isFolder && !IsLink(child)) pending.Enqueue((DirectoryInfo)child);
                    if (!reported.Contains(child.FullName) && query.Matches(child)
                        && (child.Name.Contains(text, StringComparison.OrdinalIgnoreCase)
                            || (readContents && !isFolder && ContentContains((FileInfo)child, text, ct)))
                        && reported.Add(child.FullName))
                        batch.Add(Entry(child, isFolder));
                    Flush(batch, flushed, output, "scan", done: false);
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
        output.TryWrite(new SearchBatch(batch.ToList(), true, "scan"));
    }

    /// <summary>
    /// Whether a text-like file (by extension, at most <see cref="MaxContentScanBytes"/>) contains
    /// <paramref name="text"/>, ignoring case. Honours UTF-8/UTF-16/UTF-32 BOMs, otherwise reads UTF-8. Files that
    /// look binary (a NUL in the first 4 KB, without a UTF-16/32 BOM) and online-only cloud files are skipped.
    /// </summary>
    internal static bool ContentContains(FileInfo file, string text, CancellationToken ct)
    {
        if (text.Length == 0) return false;
        string ext = Path.GetExtension(file.Name);
        if (ext.Length < 2 || !TextExtensions.Contains(ext[1..])) return false;
        try
        {
            if (file.Length > MaxContentScanBytes || CloudFiles.IsOnlineOnly(file.FullName)) return false;
            using var stream = new FileStream(file.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 4096, FileOptions.SequentialScan);

            var head = new byte[4096];
            int headLength = stream.ReadAtLeast(head, head.Length, throwOnEndOfStream: false);
            bool wide = headLength >= 2 && ((head[0] == 0xFF && head[1] == 0xFE) || (head[0] == 0xFE && head[1] == 0xFF))
                        || headLength >= 4 && head[0] == 0 && head[1] == 0 && head[2] == 0xFE && head[3] == 0xFF;
            if (!wide && Array.IndexOf(head, (byte)0, 0, headLength) >= 0) return false;
            stream.Position = 0;

            using var reader = new StreamReader(stream, new UTF8Encoding(false), detectEncodingFromByteOrderMarks: true, bufferSize: 65536);
            var buffer = new char[65536];
            string carry = "";
            int read;
            while ((read = reader.Read(buffer, 0, buffer.Length)) > 0)
            {
                ct.ThrowIfCancellationRequested();
                // Keep the last few characters of each chunk so a match spanning two chunks is still found.
                string chunk = carry + new string(buffer, 0, read);
                if (chunk.Contains(text, StringComparison.OrdinalIgnoreCase)) return true;
                carry = chunk[^Math.Min(text.Length - 1, chunk.Length)..];
            }
            return false;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { return false; }
    }

    private static void Flush(List<FileEntry> batch, Stopwatch flushed, ChannelWriter<SearchBatch> output, string source, bool done)
    {
        if (batch.Count == 0 || (batch.Count < BatchSize && flushed.Elapsed < FlushEvery)) return;
        output.TryWrite(new SearchBatch(batch.ToList(), done, source));
        batch.Clear();
        flushed.Restart();
    }

    private static FileSystemInfo? Info(string path)
    {
        try
        {
            FileSystemInfo info = Directory.Exists(path) ? new DirectoryInfo(path) : new FileInfo(path);
            return info.Exists ? info : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { return null; }
    }

    private static FileEntry Entry(FileSystemInfo info, bool isFolder) =>
        new(info.FullName, info.Name, isFolder, isFolder ? null : ((FileInfo)info).Length, info.LastWriteTime,
            Kinds.KindOf(info.Name, isFolder), (info.Attributes & FileAttributes.Hidden) != 0,
            Detail: $"In {Path.GetDirectoryName(info.FullName.TrimEnd('\\'))}");
}
