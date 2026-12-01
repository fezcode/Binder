namespace Binder.Core.Model;

public sealed record FileEntry(string Path, string Name, bool IsFolder, long? Size, DateTime Modified, string Kind, bool IsHidden);

public enum ReadStatus { Ok, AccessDenied, NotFound, Error }

/// <param name="Message">For <see cref="ReadStatus.Error"/>: why the folder could not be read.</param>
public sealed record ReadResult(IReadOnlyList<FileEntry> Entries, ReadStatus Status, string? Message = null)
{
    public static ReadResult Denied { get; } = new([], ReadStatus.AccessDenied);
    public static ReadResult Missing { get; } = new([], ReadStatus.NotFound);
    public static ReadResult Failed(string message) => new([], ReadStatus.Error, message);
}
