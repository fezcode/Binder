using Binder.Core.Shell;

namespace Binder.Core.Model;

public enum SortColumn { Name, Modified, Size, Kind, Created }

public sealed record SortSpec(SortColumn Column, bool Ascending)
{
    public static SortSpec Default { get; } = new(SortColumn.Name, true);

    /// <summary>Folders on top (Windows convention), then the chosen column, ties broken by natural name order.</summary>
    public int Compare(FileEntry a, FileEntry b)
    {
        if (a.IsFolder != b.IsFolder) return a.IsFolder ? -1 : 1;
        int byName = NativeMethods.StrCmpLogicalW(a.Name, b.Name);
        int primary = Column switch
        {
            SortColumn.Modified => a.Modified.CompareTo(b.Modified),
            SortColumn.Created => (a.Created ?? DateTime.MinValue).CompareTo(b.Created ?? DateTime.MinValue),
            SortColumn.Size => (a.Size ?? -1).CompareTo(b.Size ?? -1),
            SortColumn.Kind => string.Compare(a.Kind, b.Kind, StringComparison.CurrentCultureIgnoreCase),
            _ => byName,
        };
        if (!Ascending) primary = -primary;
        return primary != 0 ? primary : byName;
    }
}
