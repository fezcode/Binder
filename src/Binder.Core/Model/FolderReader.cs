using System.Security;
using Binder.Core.Shell;

namespace Binder.Core.Model;

/// <summary>Reads one folder's direct children on the thread pool.</summary>
public sealed class FolderReader
{
    private const FileAttributes Protected = FileAttributes.Hidden | FileAttributes.System;
    private readonly IKindProvider kinds;
    private readonly Func<string, EnumerationOptions, IEnumerable<FileSystemInfo>> enumerate;

    public FolderReader(IKindProvider kinds)
        : this(kinds, (folder, options) => new DirectoryInfo(folder).EnumerateFileSystemInfos("*", options)) { }

    /// <param name="enumerate">Lists a folder; replaceable so tests can simulate I/O failures.</param>
    public FolderReader(IKindProvider kinds, Func<string, EnumerationOptions, IEnumerable<FileSystemInfo>> enumerate)
    {
        this.kinds = kinds;
        this.enumerate = enumerate;
    }

    public Task<ReadResult> ReadAsync(string folder, bool showHidden, CancellationToken ct) =>
        Task.Run(() => Read(folder, showHidden, ct), ct);

    private ReadResult Read(string folder, bool showHidden, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (!Directory.Exists(folder)) return ReadResult.Missing;

        var options = new EnumerationOptions
        {
            // Non-recursive, so this only affects the folder itself: we want to know when it is denied.
            IgnoreInaccessible = false,
            AttributesToSkip = showHidden ? 0 : FileAttributes.Hidden,
            ReturnSpecialDirectories = false,
        };
        var list = new List<FileEntry>();
        try
        {
            int n = 0;
            foreach (var info in enumerate(folder, options))
            {
                if ((++n & 255) == 0) ct.ThrowIfCancellationRequested();
                var attrs = info.Attributes;
                // Protected operating-system files stay hidden even with "show hidden", as in Explorer.
                if ((attrs & Protected) == Protected) continue;
                bool isFolder = (attrs & FileAttributes.Directory) != 0;
                list.Add(new FileEntry(
                    info.FullName,
                    info.Name,
                    isFolder,
                    isFolder ? null : ((FileInfo)info).Length,
                    info.LastWriteTime,
                    kinds.KindOf(info.Name, isFolder),
                    (attrs & FileAttributes.Hidden) != 0) { Created = info.CreationTime, Accessed = info.LastAccessTime, Attributes = attrs });
            }
        }
        catch (UnauthorizedAccessException) { return ReadResult.Denied; }
        catch (DirectoryNotFoundException) { return ReadResult.Missing; }
        // Dropped network share, device not ready, cloud provider offline, corrupt folder…
        catch (Exception e) when (e is IOException or SecurityException) { return ReadResult.Failed(e.Message); }
        ct.ThrowIfCancellationRequested();
        return new ReadResult(list, ReadStatus.Ok);
    }
}
