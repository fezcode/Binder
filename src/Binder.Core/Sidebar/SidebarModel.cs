using Binder.Core.Places;
using Binder.Core.Shell;

namespace Binder.Core.Sidebar;

public enum SidebarIcon
{
    Applications, Desktop, Documents, Downloads, Cloud, Home, Drive, RemovableDrive,
    Recents, Shared, ThisPc, Network, RecycleBin, Folder,
}

public sealed record SidebarItem(string Title, string Path, SidebarIcon Icon);

/// <param name="Title">Empty for the untitled top section (Recents, Shared).</param>
public sealed record SidebarSection(string Title, IReadOnlyList<SidebarItem> Items);

/// <summary>A drive as the sidebar needs it (testable stand-in for <see cref="DriveInfo"/>).</summary>
public sealed record DriveSpec(string Root, string? Label, bool Ready, bool Removable);

public static class SidebarModel
{
    /// <summary>Favorites when the user hasn't customised them.</summary>
    public static IReadOnlyList<string> DefaultFavorites =>
        [KnownFolders.Programs, KnownFolders.Desktop, KnownFolders.Documents, KnownFolders.Downloads];

    public static IReadOnlyList<SidebarSection> Build(IEnumerable<DriveInfo> drives, IReadOnlyList<string>? favorites) =>
        Build(drives.Select(ToSpec), favorites);

    /// <param name="favorites">The user's favorites in order (null = defaults). Folders that no longer exist are left out.</param>
    public static IReadOnlyList<SidebarSection> Build(IEnumerable<DriveSpec> drives, IReadOnlyList<string>? favorites)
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

        return [top, new SidebarSection("Favorites", favs), new SidebarSection("Locations", locations)];
    }

    private static bool Same(string a, string b) => string.Equals(a.TrimEnd('\\'), b.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);

    private static string FavoriteTitle(string path) =>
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
        return new DriveSpec(d.Name, label, ready, d.DriveType == DriveType.Removable);
    }
}
