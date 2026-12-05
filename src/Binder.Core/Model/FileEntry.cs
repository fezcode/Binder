namespace Binder.Core.Model;

/// <param name="Detail">Extra context shown in place of the kind ("Deleted from C:\Docs", "In C:\Docs" for a search hit).</param>
public sealed record FileEntry(string Path, string Name, bool IsFolder, long? Size, DateTime Modified, string Kind, bool IsHidden, string? Detail = null)
{
    /// <summary>When the item was created, where known (real folders).</summary>
    public DateTime? Created { get; init; }
}

public enum ReadStatus { Ok, AccessDenied, NotFound, Error }

/// <param name="Message">For <see cref="ReadStatus.Error"/>: why the folder could not be read.</param>
public sealed record ReadResult(IReadOnlyList<FileEntry> Entries, ReadStatus Status, string? Message = null)
{
    public static ReadResult Denied { get; } = new([], ReadStatus.AccessDenied);
    public static ReadResult Missing { get; } = new([], ReadStatus.NotFound);
    public static ReadResult Failed(string message) => new([], ReadStatus.Error, message);
}
