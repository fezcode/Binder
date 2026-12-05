namespace Binder.Core.Model;

/// <summary>The List view's optional columns, in display order (Name is always first and always shown).</summary>
public enum ListColumn { Modified, Created, Size, Kind, Tags, Dimensions, Duration, Authors, Accessed, Extension, Where, Attributes, Comments, Owner }

public static class ListColumns
{
    public static IReadOnlyList<ListColumn> All { get; } = Enum.GetValues<ListColumn>();

    public static IReadOnlyList<ListColumn> Default { get; } = [ListColumn.Modified, ListColumn.Size, ListColumn.Kind];

    public static string Title(ListColumn c) => c switch
    {
        ListColumn.Modified => "Date Modified",
        ListColumn.Created => "Date Created",
        ListColumn.Duration => "Length",
        ListColumn.Accessed => "Date Accessed",
        _ => c.ToString(),
    };

    /// <summary>The column a header click sorts by, or null (Tags isn't sortable).</summary>
    public static SortColumn? SortsBy(ListColumn c) => c switch
    {
        ListColumn.Modified => SortColumn.Modified,
        ListColumn.Created => SortColumn.Created,
        ListColumn.Size => SortColumn.Size,
        ListColumn.Kind => SortColumn.Kind,
        ListColumn.Accessed => SortColumn.Accessed,
        ListColumn.Extension => SortColumn.Extension,
        _ => null,
    };

    /// <summary>Distinct, in display order.</summary>
    public static IReadOnlyList<ListColumn> Normalize(IEnumerable<ListColumn>? columns) =>
        columns is null ? Default : All.Where(columns.Contains).ToList();

    public static IReadOnlyList<ListColumn> Toggle(IReadOnlyList<ListColumn> columns, ListColumn c) =>
        Normalize(columns.Contains(c) ? columns.Where(x => x != c) : columns.Append(c));
}
