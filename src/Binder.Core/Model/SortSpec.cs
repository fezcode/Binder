using Binder.Core.Shell;

namespace Binder.Core.Model;

public enum SortColumn { Name, Modified, Size, Kind, Created, Accessed, Extension }

/// <param name="FoldersFirst">Keep folders on top (Windows convention, the default) or sort them in with files.</param>
public sealed record SortSpec(SortColumn Column, bool Ascending, bool FoldersFirst = true)
{
    public static SortSpec Default { get; } = new(SortColumn.Name, true);

    /// <summary>Folders on top unless turned off, then the chosen column, ties broken by natural name order.</summary>
    public int Compare(FileEntry a, FileEntry b)
    {
        if (FoldersFirst && a.IsFolder != b.IsFolder) return a.IsFolder ? -1 : 1;
        if (Column == SortColumn.Name) return Ascending ? NativeMethods.StrCmpLogicalW(a.Name, b.Name) : -NativeMethods.StrCmpLogicalW(a.Name, b.Name);
        int primary = Column switch
        {
            SortColumn.Modified => a.Modified.CompareTo(b.Modified),
            SortColumn.Created => (a.Created ?? DateTime.MinValue).CompareTo(b.Created ?? DateTime.MinValue),
            SortColumn.Accessed => (a.Accessed ?? DateTime.MinValue).CompareTo(b.Accessed ?? DateTime.MinValue),
            SortColumn.Extension => string.Compare(a.IsFolder ? "" : Path.GetExtension(a.Name), b.IsFolder ? "" : Path.GetExtension(b.Name), StringComparison.OrdinalIgnoreCase),
            SortColumn.Size => (a.Size ?? -1).CompareTo(b.Size ?? -1),
            SortColumn.Kind => string.Compare(a.Kind, b.Kind, StringComparison.CurrentCultureIgnoreCase),
            _ => 0,
        };
        if (!Ascending) primary = -primary;
        // The natural name order (a native call) only when the column ties.
        return primary != 0 ? primary : NativeMethods.StrCmpLogicalW(a.Name, b.Name);
    }
}
