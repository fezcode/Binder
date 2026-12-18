using Binder.Core.Places;
using Binder.Core.Shell;

namespace Binder.Core.Sidebar;

public enum SidebarIcon
{
    Applications, Desktop, Documents, Downloads, Cloud, Home, Drive, RemovableDrive,
    Recents, Shared, ThisPc, Network, RecycleBin, Folder, Pinned, Tag, Search, Server,
}

/// <param name="Tag">For a Tags entry: its colour.</param>
public sealed record SidebarItem(string Title, string Path, SidebarIcon Icon, Polish.TagColor? Tag = null);

/// <summary>A search kept in the sidebar (Finder's Smart Folder): a name and its binder:search location.</summary>
public sealed record SavedSearch(string Name, string Location);

/// <param name="Title">Empty for the untitled top section (Recents, Shared).</param>
public sealed record SidebarSection(string Title, IReadOnlyList<SidebarItem> Items);

/// <summary>A drive as the sidebar needs it (testable stand-in for <see cref="DriveInfo"/>).</summary>
public sealed record DriveSpec(string Root, string? Label, bool Ready, bool Removable);

public static class SidebarModel
{
    /// <summary>Favorites when the user hasn't customised them.</summary>
    public static IReadOnlyList<string> DefaultFavorites =>
        [KnownFolders.Programs, KnownFolders.Desktop, KnownFolders.Documents, KnownFolders.Downloads];

    public static IReadOnlyList<SidebarSection> Build(IEnumerable<DriveInfo> drives, IReadOnlyList<string>? favorites,
        IReadOnlyList<string>? pinned = null, IReadOnlyCollection<string>? hidden = null, IReadOnlyList<SavedSearch>? saved = null,
        IReadOnlyList<Remote.ServerEntry>? servers = null) =>
        Build(drives.Select(ToSpec), favorites, pinned, hidden, saved, servers);

    /// <param name="favorites">The user's favorites in order (null = defaults). Folders that no longer exist are left out.</param>
    /// <param name="pinned">Pinned folders in order (shown in their own section when there are any).</param>
    /// <param name="hidden">Paths of built-in entries (Recents, drives, tags…) the user turned off.</param>
    /// <param name="servers">Saved servers, or null while Servers are off (no section at all).</param>
    public static IReadOnlyList<SidebarSection> Build(IEnumerable<DriveSpec> drives, IReadOnlyList<string>? favorites,
        IReadOnlyList<string>? pinned = null, IReadOnlyCollection<string>? hidden = null, IReadOnlyList<SavedSearch>? saved = null,
        IReadOnlyList<Remote.ServerEntry>? servers = null)
    {
        var off = new HashSet<string>(hidden ?? [], StringComparer.OrdinalIgnoreCase);
        var all = BuildAll(drives, favorites, pinned).ToList();
        // Saved searches go just before Tags; they're the user's own, so never hidden.
        all.Insert(all.Count - 1, new SidebarSection("Saved Searches", (saved ?? []).Select(s => new SidebarItem(s.Name, s.Location, SidebarIcon.Search)).ToList()));
        // Servers follow Locations; they're the user's own too.
        all.Insert(all.FindIndex(s => s.Title == "Locations") + 1, new SidebarSection("Servers", (servers ?? []).Select(s => new SidebarItem(s.Name, ServerPath(s), SidebarIcon.Server)).ToList()));
        return all
            .Select(s => s.Title is "Favorites" or "Pinned" or "Saved Searches" or "Servers" ? s : s with { Items = s.Items.Where(i => !off.Contains(i.Path)).ToList() })
            .Where(s => s.Items.Count > 0)
            .ToList();
    }

    /// <summary>Every built-in entry the user can turn on or off (for Edit Sidebar), by section.</summary>
    public static IReadOnlyList<SidebarSection> Hideable(IEnumerable<DriveInfo> drives) =>
        BuildAll(drives.Select(ToSpec), [], []).Where(s => s.Title is not ("Favorites" or "Pinned")).ToList();

    private static IReadOnlyList<SidebarSection> BuildAll(IEnumerable<DriveSpec> drives, IReadOnlyList<string>? favorites, IReadOnlyList<string>? pinned)
    {
        var top = new SidebarSection("",
        [
            new("Recents", Location.Recents, SidebarIcon.Recents),
            new("Shared", Location.Shared, SidebarIcon.Shared),
        ]);

        var favs = (favorites ?? DefaultFavorites)
            .Where(Directory.Exists)
            .Select(p => new SidebarItem(FavoriteTitle(p), p, FavoriteIcon(p)))
            .ToList();

        var locations = new List<SidebarItem>();
        if (KnownFolders.OneDrive is { } od) locations.Add(new("OneDrive", od, SidebarIcon.Cloud));
        locations.Add(new(Environment.UserName, KnownFolders.Home, SidebarIcon.Home));
        locations.Add(new("This PC", Location.ThisPc, SidebarIcon.ThisPc));
        foreach (var d in drives.Where(d => d.Ready))
            locations.Add(new(DriveTitle(d.Root, d.Label), d.Root, d.Removable ? SidebarIcon.RemovableDrive : SidebarIcon.Drive));
        locations.Add(new("Network", Location.Network, SidebarIcon.Network));
        locations.Add(new("Recycle Bin", Location.RecycleBin, SidebarIcon.RecycleBin));

        var pins = (pinned ?? [])
            .Where(Directory.Exists)
            .Select(p => new SidebarItem(FavoriteTitle(p), p, SidebarIcon.Pinned))
            .ToList();
        var tags = Enum.GetValues<Polish.TagColor>()
            .Select(c => new SidebarItem(c.ToString(), Location.Tag(c), SidebarIcon.Tag, c))
            .ToList();

        return [top, new SidebarSection("Pinned", pins), new SidebarSection("Favorites", favs),
            new SidebarSection("Locations", locations), new SidebarSection("Tags", tags)];
    }

    /// <summary>Where a saved server's sidebar entry goes: its start folder, else its root (the window then opens the login folder).</summary>
    public static string ServerPath(Remote.ServerEntry s)
    {
        var root = Settings.BinderSettings.RootOf(s);
        return s.StartPath is { Length: > 0 } start && Remote.RemoteLocation.Parse(root.Format().TrimEnd('/') + "/" + start.TrimStart('/')) is { } at
            ? at.Format() : root.Format();
    }

    private static bool Same(string a, string b) => string.Equals(a.TrimEnd('\\'), b.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);

    /// <summary>How a favorite or pinned folder is named in the sidebar ("Applications" for the Start menu's Programs).</summary>
    public static string FavoriteTitle(string path) =>
        Same(path, KnownFolders.Programs) ? "Applications" : Path.GetFileName(path.TrimEnd('\\')) is { Length: > 0 } n ? n : path;

    private static SidebarIcon FavoriteIcon(string path) =>
        Same(path, KnownFolders.Programs) ? SidebarIcon.Applications
        : Same(path, KnownFolders.Desktop) ? SidebarIcon.Desktop
        : Same(path, KnownFolders.Documents) ? SidebarIcon.Documents
        : Same(path, KnownFolders.Downloads) ? SidebarIcon.Downloads
        : SidebarIcon.Folder;

    /// <summary>"Local Disk (C:)" or "LABEL (E:)".</summary>
    public static string DriveTitle(string root, string? label) =>
        $"{(string.IsNullOrWhiteSpace(label) ? "Local Disk" : label)} ({root.TrimEnd('\\')})";

    public static string DriveTitle(string root)
    {
        try { return DriveTitle(root, new DriveInfo(root).VolumeLabel); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { return DriveTitle(root, null); }
    }

    private static DriveSpec ToSpec(DriveInfo d)
    {
        bool ready = d.IsReady;
        string? label = null;
        if (ready)
        {
            try { label = d.VolumeLabel; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
        // Removable: the ones Explorer can eject. USB sticks and cards, CD/DVD drives, and disks Windows calls fixed
        // that are really external (USB/FireWire hard disks, mounted VHDs and disc images).
        bool ejectable = d.DriveType is DriveType.Removable or DriveType.CDRom
            || (ready && d.DriveType == DriveType.Fixed && Binder.Core.Shell.DriveEject.IsEjectable(d.DriveType, Binder.Core.Shell.DriveEject.BusOf(d.Name)));
        return new DriveSpec(d.Name, label, ready, ejectable);
    }
}
