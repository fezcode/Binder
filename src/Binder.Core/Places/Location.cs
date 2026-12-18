namespace Binder.Core.Places;

/// <summary><see cref="Server"/> is an SMB server (\\host); <see cref="Remote"/> is an SFTP place (sftp://…).</summary>
public enum LocationKind { Folder, Zip, ThisPc, Recycle, Network, Server, Recents, Shared, Search, Tag, Remote }

/// <summary>
/// Where the list is looking. Real folders are plain paths; virtual places use a <c>binder:</c> scheme;
/// a path that runs through a .zip file is a ZIP location. Kept as strings so history, settings and the
/// path bar work the same for every kind.
/// </summary>
public static class Location
{
    public const string ThisPc = "binder:thispc";
    public const string RecycleBin = "binder:recycle";
    public const string Network = "binder:network";
    public const string Recents = "binder:recents";
    public const string Shared = "binder:shared";
    private const string SearchPrefix = "binder:search?";
    private const string TagPrefix = "binder:tag?c=";

    /// <summary>Every item carrying <paramref name="color"/> that Binder knows of.</summary>
    public static string Tag(Polish.TagColor color) => TagPrefix + color;

    public static Polish.TagColor? ParseTag(string location) =>
        location.StartsWith(TagPrefix, StringComparison.Ordinal) && Enum.TryParse<Polish.TagColor>(location[TagPrefix.Length..], out var c) ? c : null;

    public static LocationKind KindOf(string location)
    {
        switch (location)
        {
            case ThisPc: return LocationKind.ThisPc;
            case RecycleBin: return LocationKind.Recycle;
            case Network: return LocationKind.Network;
            case Recents: return LocationKind.Recents;
            case Shared: return LocationKind.Shared;
        }
        if (IsRemote(location)) return LocationKind.Remote;
        if (location.StartsWith(SearchPrefix, StringComparison.Ordinal)) return LocationKind.Search;
        if (location.StartsWith(TagPrefix, StringComparison.Ordinal)) return LocationKind.Tag;
        if (IsServer(location)) return LocationKind.Server;
        return SplitZip(location) is not null ? LocationKind.Zip : LocationKind.Folder;
    }

    /// <summary>An SFTP place (<c>sftp://…</c>).</summary>
    public static bool IsRemote(string location) => Remote.RemoteLocation.IsRemote(location);

    /// <summary>"\\server" with no share part.</summary>
    private static bool IsServer(string location) =>
        location.StartsWith(@"\\", StringComparison.Ordinal) && !location.StartsWith(@"\\?\", StringComparison.Ordinal)
        && location.TrimEnd('\\').Count(c => c == '\\') == 2;

    public static bool IsVirtual(string location) => KindOf(location) is not (LocationKind.Folder or LocationKind.Zip);

    /// <summary>Only real folders and server folders accept pasted, dropped or new items.</summary>
    public static bool IsWritable(string location) => KindOf(location) is LocationKind.Folder or LocationKind.Remote;

    public static string Title(string location) => KindOf(location) switch
    {
        LocationKind.ThisPc => "This PC",
        LocationKind.Recycle => "Recycle Bin",
        LocationKind.Network => "Network",
        LocationKind.Recents => "Recents",
        LocationKind.Shared => "Shared",
        LocationKind.Search => $"Search “{ParseSearch(location)?.Query}”",
        LocationKind.Server => location.TrimEnd('\\'),
        LocationKind.Tag => ParseTag(location)?.ToString() ?? "Tag",
        LocationKind.Remote => Remote.RemoteLocation.Parse(location) is { } r ? (r.Path == "/" ? (r.User is null ? "" : r.User + "@") + r.Host : r.Name) : location,
        _ => Path.GetFileName(location.TrimEnd('\\')) is { Length: > 0 } name ? name : location,
    };

    public static string Search(string folder, string query) =>
        $"{SearchPrefix}in={Uri.EscapeDataString(folder)}&q={Uri.EscapeDataString(query)}";

    public static (string Folder, string Query)? ParseSearch(string location)
    {
        if (!location.StartsWith(SearchPrefix, StringComparison.Ordinal)) return null;
        string? folder = null, query = null;
        foreach (var part in location[SearchPrefix.Length..].Split('&'))
        {
            int eq = part.IndexOf('=');
            if (eq < 0) continue;
            string value = Uri.UnescapeDataString(part[(eq + 1)..]);
            if (part[..eq] == "in") folder = value; else if (part[..eq] == "q") query = value;
        }
        return folder is null || query is null ? null : (folder, query);
    }

    /// <summary>For a path through a .zip file: the archive on disk and the path inside it ("in/x"); otherwise null.</summary>
    public static (string ZipFile, string Inner)? SplitZip(string location)
    {
        if (location.StartsWith("binder:", StringComparison.Ordinal)) return null;
        string path = location.TrimEnd('\\');
        // Only a path with a ".zip" segment can be inside an archive; anything else needs no disk check.
        if (!HasZipSegment(path)) return null;
        // Walk up until an existing item: if it is a .zip file, everything below it lives inside the archive.
        string? current = path;
        while (!string.IsNullOrEmpty(current))
        {
            if (File.Exists(current))
            {
                if (!current.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)) return null;
                string inner = path.Length > current.Length ? path[(current.Length + 1)..].Replace('\\', '/') : "";
                return (current, inner);
            }
            if (Directory.Exists(current)) return null;
            current = Path.GetDirectoryName(current);
        }
        return null;
    }

    private static bool HasZipSegment(string path)
    {
        for (int i = path.IndexOf(".zip", StringComparison.OrdinalIgnoreCase); i >= 0; i = path.IndexOf(".zip", i + 1, StringComparison.OrdinalIgnoreCase))
            if (i + 4 == path.Length || path[i + 4] == '\\') return true;
        return false;
    }
}
