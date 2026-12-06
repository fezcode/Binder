namespace Binder.Core.Model;

public enum RowNote { None, Loading, AccessDenied, Empty, Error, Group }

/// <summary>
/// One visible row. For a note row (Loading / AccessDenied / Empty) <see cref="Entry"/> is the folder the
/// note belongs to and <see cref="Depth"/> is the child depth.
/// </summary>
public sealed record TreeRow(FileEntry Entry, int Depth, bool IsExpanded, RowNote Note)
{
    /// <summary>Stable identity for list diffing. A Group row's Entry is a stand-in whose Name is the group title.</summary>
    public string Key => Note == RowNote.None ? Entry.Path : Entry.Path + "|" + Note;
}

/// <summary>
/// The list view's model: a folder's entries with folders expanded in place, flattened into rows.
/// Collapsing keeps a folder's children and its expanded descendants, so re-expanding restores them.
/// </summary>
public sealed class ExpandableTree
{
    private static readonly StringComparer Paths = StringComparer.OrdinalIgnoreCase;
    private readonly HashSet<string> expanded = new(Paths);
    private readonly Dictionary<string, ReadResult> children = new(Paths);
    private readonly HashSet<string> visibleExpanded = new(Paths);
    private string? folder;
    private IReadOnlyList<FileEntry> root = [];
    private SortSpec sort = SortSpec.Default;
    private GroupBy group = GroupBy.None;

    public IReadOnlyList<TreeRow> Rows { get; private set; } = [];
    public IReadOnlyCollection<string> ExpandedPaths => visibleExpanded;
    public string? Folder => folder;
    public SortSpec CurrentSort => sort;
    public event Action? RowsChanged;

    public void SetRoot(string folderPath, IReadOnlyList<FileEntry> entries)
    {
        if (folder is null || !Paths.Equals(folder, folderPath))
        {
            expanded.Clear();
            children.Clear();
            sortedCache.Clear(); // another folder: the old listings can go
        }
        else
        {
            Prune(folderPath, entries);
        }
        folder = folderPath;
        root = entries;
        Rebuild();
    }

    public bool IsExpanded(string folderPath) => expanded.Contains(folderPath);

    public void Expand(string folderPath)
    {
        if (!expanded.Add(folderPath)) return;
        Rebuild();
    }

    public void SetChildren(string folderPath, ReadResult result)
    {
        if (children.TryGetValue(folderPath, out _)) Prune(folderPath, result.Entries);
        children[folderPath] = result;
        Rebuild();
    }

    public void Collapse(string folderPath)
    {
        if (!expanded.Remove(folderPath)) return;
        Rebuild();
    }

    public void Sort(SortSpec spec)
    {
        if (spec == sort) return; // opening a folder re-applies its view: no second sort of the same list
        sort = spec;
        sortedCache.Clear();
        Rebuild();
    }

    // Each listing (the root's entries, or one folder's children) sorted once per sort spec. A list is replaced, never
    // changed in place, so its identity says whether it needs sorting again: expanding one folder doesn't re-sort the
    // thousands of rows around it.
    private readonly Dictionary<IReadOnlyList<FileEntry>, List<FileEntry>> sortedCache = new(ReferenceEqualityComparer.Instance);

    private List<FileEntry> Sorted(IReadOnlyList<FileEntry> entries)
    {
        if (sortedCache.TryGetValue(entries, out var sorted)) return sorted;
        sorted = entries.ToList();
        sorted.Sort(sort.Compare);
        if (sortedCache.Count > 64) sortedCache.Clear(); // refreshes replace lists: drop the stale ones now and then
        sortedCache[entries] = sorted;
        return sorted;
    }

    public GroupBy CurrentGroup => group;

    /// <summary>Top-level items under group headers (Finder's "Use Groups"); expanded folders stay under their group.</summary>
    public void SetGroup(GroupBy by)
    {
        if (group == by) return;
        group = by;
        Rebuild();
    }

    // Forget expansion and cached children for sub-folders of parentPath that no longer exist.
    private void Prune(string parentPath, IReadOnlyList<FileEntry> current)
    {
        var alive = new HashSet<string>(current.Where(e => e.IsFolder).Select(e => e.Path), Paths);
        bool Gone(string p) => Paths.Equals(Path.GetDirectoryName(p), parentPath) && !alive.Contains(p);
        var dead = expanded.Concat(children.Keys).Where(Gone).Distinct(Paths).ToList();
        foreach (var d in dead)
        {
            string prefix = d.TrimEnd('\\') + "\\";
            expanded.RemoveWhere(p => Paths.Equals(p, d) || p.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));
            foreach (var k in children.Keys.Where(k => Paths.Equals(k, d) || k.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)).ToList())
                children.Remove(k);
        }
    }

    private int batchDepth;
    private bool rebuildPending;

    /// <summary>Groups several changes into one rebuild (and one <see cref="RowsChanged"/>) when disposed.</summary>
    public IDisposable Batch()
    {
        batchDepth++;
        return new BatchScope(this);
    }

    private sealed class BatchScope(ExpandableTree tree) : IDisposable
    {
        private bool done;
        public void Dispose()
        {
            if (done) return;
            done = true;
            if (--tree.batchDepth == 0 && tree.rebuildPending) tree.Rebuild();
        }
    }

    /// <summary>The message for an <see cref="RowNote.Error"/> row under <paramref name="folderPath"/>.</summary>
    public string? ErrorFor(string folderPath) => children.TryGetValue(folderPath, out var r) ? r.Message : null;

    private void Rebuild()
    {
        if (batchDepth > 0)
        {
            rebuildPending = true;
            return;
        }
        rebuildPending = false;
        var rows = new List<TreeRow>();
        visibleExpanded.Clear();
        if (group == GroupBy.None) Walk(root, 0, rows);
        else
            foreach (var g in Grouping.Group(root, group, DateTime.Now, sort.Compare))
            {
                var header = new FileEntry((folder ?? "") + "\0group:" + g.Title, g.Title, false, null, default, "", false);
                rows.Add(new TreeRow(header, 0, false, RowNote.Group));
                Walk(g.Entries, 0, rows);
            }
        Rows = rows;
        RowsChanged?.Invoke();
    }

    private void Walk(IReadOnlyList<FileEntry> entries, int depth, List<TreeRow> rows)
    {
        foreach (var e in Sorted(entries))
        {
            bool open = e.IsFolder && expanded.Contains(e.Path);
            rows.Add(new TreeRow(e, depth, open, RowNote.None));
            if (!open) continue;
            visibleExpanded.Add(e.Path);
            if (!children.TryGetValue(e.Path, out var r)) rows.Add(new TreeRow(e, depth + 1, false, RowNote.Loading));
            else if (r.Status == ReadStatus.AccessDenied) rows.Add(new TreeRow(e, depth + 1, false, RowNote.AccessDenied));
            else if (r.Status is ReadStatus.Error or ReadStatus.NotFound) rows.Add(new TreeRow(e, depth + 1, false, RowNote.Error));
            else if (r.Entries.Count == 0) rows.Add(new TreeRow(e, depth + 1, false, RowNote.Empty));
            else Walk(r.Entries, depth + 1, rows);
        }
    }
}
