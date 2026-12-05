using System.Globalization;

namespace Binder.Core.Model;

public enum GroupBy { None, Kind, DateModified, Size }

public sealed record EntryGroup(string Title, IReadOnlyList<FileEntry> Entries);

/// <summary>
/// Finder/Explorer "Group by". Groups are never empty and every entry lands in exactly one group.
/// Boundaries always belong to the group on their newer/larger side:
/// <list type="bullet">
/// <item>Date: "Today" from local midnight (and anything in the future); "Yesterday" the whole previous calendar day;
/// "Previous 7 Days" 2–7 calendar days ago; "Previous 30 Days" 8–30 days ago; then month names for the rest of the
/// current year and year numbers before that.</item>
/// <item>Size (binary units): Empty 0 (or unknown); Tiny 1 B to 16 KiB − 1; Small 16 KiB to 1 MiB − 1; Medium 1 MiB to
/// 128 MiB − 1; Large 128 MiB to 1 GiB − 1; Huge 1 GiB and up.</item>
/// </list>
/// </summary>
public static class Grouping
{
    public const string FolderKind = "Folder";

    private const long KB = 1024, MB = 1024 * KB, GB = 1024 * MB;

    private static readonly string[] SizeTitles =
    [
        "Folders", "Empty", "Tiny (under 16 KB)", "Small (16 KB – 1 MB)", "Medium (1 – 128 MB)",
        "Large (128 MB – 1 GB)", "Huge (over 1 GB)",
    ];

    public static IReadOnlyList<EntryGroup> Group(IEnumerable<FileEntry> entries, GroupBy by, DateTime now, Comparison<FileEntry> order)
    {
        var comparer = Comparer<FileEntry>.Create(order);
        var list = entries.ToList();
        return by switch
        {
            GroupBy.None => list.Count == 0 ? [] : [new EntryGroup("", Sorted(list, comparer))],
            GroupBy.Kind => Build(list, comparer, e => e.Kind ?? "", k => k,
                Comparer<string>.Create((a, b) => KindOrder(a).CompareTo(KindOrder(b)) is var c and not 0
                    ? c : StringComparer.CurrentCultureIgnoreCase.Compare(a, b))),
            GroupBy.DateModified => Build(list, comparer, e => DateKey(e.Modified, now), k => DateTitle(k),
                Comparer<long>.Create((a, b) => b.CompareTo(a))),
            GroupBy.Size => Build(list, comparer, SizeKey, k => SizeTitles[k], Comparer<int>.Default),
            _ => throw new ArgumentOutOfRangeException(nameof(by)),
        };
    }

    private static List<EntryGroup> Build<TKey>(List<FileEntry> list, IComparer<FileEntry> order,
        Func<FileEntry, TKey> key, Func<TKey, string> title, IComparer<TKey> keyOrder) where TKey : notnull
        => list.GroupBy(key)
            .OrderBy(g => g.Key, keyOrder)
            .Select(g => new EntryGroup(title(g.Key), Sorted(g, order)))
            .ToList();

    private static List<FileEntry> Sorted(IEnumerable<FileEntry> entries, IComparer<FileEntry> order)
        => entries.OrderBy(e => e, order).ToList(); // stable

    private static int KindOrder(string kind) => string.Equals(kind, FolderKind, StringComparison.OrdinalIgnoreCase) ? 0 : 1;

    // Date keys sort newest first (descending): relative buckets above months above years.
    private const long TodayKey = 4_000_000, YesterdayKey = 3_000_000, Week = 2_000_000, Month30 = 1_000_000;

    private static long DateKey(DateTime modified, DateTime now)
    {
        int daysAgo = (now.Date - modified.Date).Days;
        if (daysAgo <= 0) return TodayKey;
        if (daysAgo == 1) return YesterdayKey;
        if (daysAgo <= 7) return Week;
        if (daysAgo <= 30) return Month30;
        if (modified.Year == now.Year) return 100_000 + modified.Month; // month of this year
        return modified.Year;                                           // earlier years
    }

    private static string DateTitle(long key) => key switch
    {
        TodayKey => "Today",
        YesterdayKey => "Yesterday",
        Week => "Previous 7 Days",
        Month30 => "Previous 30 Days",
        > 100_000 => CultureInfo.InvariantCulture.DateTimeFormat.GetMonthName((int)(key - 100_000)),
        _ => key.ToString(CultureInfo.InvariantCulture),
    };

    private static int SizeKey(FileEntry e)
    {
        if (e.IsFolder) return 0;
        long size = e.Size ?? 0;
        return size switch
        {
            <= 0 => 1,
            < 16 * KB => 2,
            < MB => 3,
            < 128 * MB => 4,
            < GB => 5,
            _ => 6,
        };
    }
}
