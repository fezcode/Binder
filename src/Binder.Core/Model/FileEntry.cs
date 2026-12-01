namespace Binder.Core.Model;

public sealed record FileEntry(string Path, string Name, bool IsFolder, long? Size, DateTime Modified, string Kind, bool IsHidden);

public enum ReadStatus { Ok, AccessDenied, NotFound }

public sealed record ReadResult(IReadOnlyList<FileEntry> Entries, ReadStatus Status)
{
    public static ReadResult Denied { get; } = new([], ReadStatus.AccessDenied);
    public static ReadResult Missing { get; } = new([], ReadStatus.NotFound);
}
