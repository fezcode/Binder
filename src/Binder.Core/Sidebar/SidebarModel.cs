using Binder.Core.Shell;

namespace Binder.Core.Sidebar;

public enum SidebarIcon { Applications, Desktop, Documents, Downloads, Cloud, Home, Drive, RemovableDrive }

public sealed record SidebarItem(string Title, string Path, SidebarIcon Icon);

public sealed record SidebarSection(string Title, IReadOnlyList<SidebarItem> Items);

/// <summary>A drive as the sidebar needs it (testable stand-in for <see cref="DriveInfo"/>).</summary>
public sealed record DriveSpec(string Root, string? Label, bool Ready, bool Removable);

public static class SidebarModel
{
    public static IReadOnlyList<SidebarSection> Build(IEnumerable<DriveInfo> drives) =>
        Build(drives.Select(ToSpec));

    public static IReadOnlyList<SidebarSection> Build(IEnumerable<DriveSpec> drives)
    {
        var favorites = new SidebarSection("Favorites",
        [
            new("Applications", KnownFolders.Programs, SidebarIcon.Applications),
            new("Desktop", KnownFolders.Desktop, SidebarIcon.Desktop),
            new("Documents", KnownFolders.Documents, SidebarIcon.Documents),
            new("Downloads", KnownFolders.Downloads, SidebarIcon.Downloads),
        ]);

        var locations = new List<SidebarItem>();
        if (KnownFolders.OneDrive is { } od) locations.Add(new("OneDrive", od, SidebarIcon.Cloud));
        locations.Add(new(Environment.UserName, KnownFolders.Home, SidebarIcon.Home));
        foreach (var d in drives.Where(d => d.Ready))
            locations.Add(new(DriveTitle(d.Root, d.Label), d.Root, d.Removable ? SidebarIcon.RemovableDrive : SidebarIcon.Drive));

        return [favorites, new SidebarSection("Locations", locations)];
    }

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
