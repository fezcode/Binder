using Binder.Core.Shell;

namespace Binder.Core.Model;

/// <summary>Reads one folder's direct children on the thread pool.</summary>
public sealed class FolderReader(IKindProvider kinds)
{
    private const FileAttributes Protected = FileAttributes.Hidden | FileAttributes.System;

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
            foreach (var info in new DirectoryInfo(folder).EnumerateFileSystemInfos("*", options))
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
                    (attrs & FileAttributes.Hidden) != 0));
            }
        }
        catch (UnauthorizedAccessException) { return ReadResult.Denied; }
        catch (DirectoryNotFoundException) { return ReadResult.Missing; }
        ct.ThrowIfCancellationRequested();
        return new ReadResult(list, ReadStatus.Ok);
    }
}
