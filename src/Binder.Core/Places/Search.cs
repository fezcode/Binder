using System.Data.OleDb;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Threading.Channels;
using Binder.Core.Model;
using Binder.Core.Shell;

namespace Binder.Core.Places;

/// <param name="Source">"index" (Windows Search) or "scan" (Binder's own filename scan).</param>
public sealed record SearchBatch(IReadOnlyList<FileEntry> Hits, bool Done, string Source);

/// <summary>
/// Finds items whose name contains the query, anywhere below a folder. Uses the Windows Search index when the
/// folder is indexed, otherwise scans names breadth-first. Results arrive in batches; cancel to stop.
/// </summary>
public static class FileSearch
{
    private const int BatchSize = 200;
    private static readonly TimeSpan FlushEvery = TimeSpan.FromMilliseconds(300);
    private static readonly KindProvider Kinds = new();
    private const string Connection = "Provider=Search.CollatorDSO;Extended Properties=\"Application=Windows\"";

    public static async IAsyncEnumerable<SearchBatch> RunAsync(string folder, string query, bool showHidden, [EnumeratorCancellation] CancellationToken ct)
    {
        var channel = Channel.CreateUnbounded<SearchBatch>(new UnboundedChannelOptions { SingleReader = true });
        var producer = Task.Run(() =>
        {
            try
            {
                // Index hits arrive first; the scan then finds what the index doesn't cover (excluded subfolders,
                // results past its cap), skipping anything already reported.
                var reported = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                IndexSearch(folder, query, channel.Writer, reported, ct);
                Scan(folder, query, showHidden, channel.Writer, reported, ct);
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
    private static bool IndexSearch(string folder, string query, ChannelWriter<SearchBatch> output, HashSet<string> reported, CancellationToken ct)
    {
        if (!IsIndexed(folder)) return false;
        var batch = new List<FileEntry>();
        try
        {
            using var conn = new OleDbConnection(Connection);
            conn.Open();
            string like = EscapeLike(query);
            using var cmd = new OleDbCommand(
                $"SELECT TOP 5000 System.ItemPathDisplay FROM SystemIndex WHERE SCOPE='{Scope(folder)}' AND System.FileName LIKE '%{like}%'", conn);
            using var reader = cmd.ExecuteReader();
            var flushed = Stopwatch.StartNew();
            while (reader is not null && reader.Read())
            {
                ct.ThrowIfCancellationRequested();
                if (reader.GetValue(0) is string path && Entry(path) is { } hit && reported.Add(hit.Path)) batch.Add(hit);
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

    private static string Scope(string folder) => "file:" + folder.Replace('\\', '/').TrimEnd('/').Replace("'", "''");

    // Windows Search LIKE: wrap wildcard characters in brackets so the user's text matches literally.
    private static string EscapeLike(string q) =>
        q.Replace("'", "''").Replace("[", "[[]").Replace("%", "[%]").Replace("_", "[_]");

    // ---- filename scan ----------------------------------------------------------------------------------

    private static void Scan(string folder, string query, bool showHidden, ChannelWriter<SearchBatch> output, HashSet<string> reported, CancellationToken ct)
    {
        var options = new EnumerationOptions
        {
            IgnoreInaccessible = true,
            // Junctions and symlinks are skipped so a scan can't loop or wander off the tree.
            AttributesToSkip = FileAttributes.ReparsePoint | (showHidden ? 0 : FileAttributes.Hidden | FileAttributes.System),
        };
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
                    if (isFolder) pending.Enqueue((DirectoryInfo)child);
                    if (child.Name.Contains(query, StringComparison.OrdinalIgnoreCase) && reported.Add(child.FullName)) batch.Add(Entry(child, isFolder));
                    Flush(batch, flushed, output, "scan", done: false);
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
        output.TryWrite(new SearchBatch(batch.ToList(), true, "scan"));
    }

    private static void Flush(List<FileEntry> batch, Stopwatch flushed, ChannelWriter<SearchBatch> output, string source, bool done)
    {
        if (batch.Count == 0 || (batch.Count < BatchSize && flushed.Elapsed < FlushEvery)) return;
        output.TryWrite(new SearchBatch(batch.ToList(), done, source));
        batch.Clear();
        flushed.Restart();
    }

    private static FileEntry? Entry(string path)
    {
        try
        {
            FileSystemInfo info = Directory.Exists(path) ? new DirectoryInfo(path) : new FileInfo(path);
            return info.Exists ? Entry(info, info is DirectoryInfo) : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { return null; }
    }

    private static FileEntry Entry(FileSystemInfo info, bool isFolder) =>
        new(info.FullName, info.Name, isFolder, isFolder ? null : ((FileInfo)info).Length, info.LastWriteTime,
            Kinds.KindOf(info.Name, isFolder), (info.Attributes & FileAttributes.Hidden) != 0,
            Detail: $"In {Path.GetDirectoryName(info.FullName.TrimEnd('\\'))}");
}
