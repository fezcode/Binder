using System.Text.Json;
using System.Text.Json.Serialization;
using Binder.Core.Model;

namespace Binder.Core.Settings;

/// <summary>The Finder-style circles on the left or right, or Windows 11 style buttons in the top-right corner.</summary>
public enum WindowButtonsPosition { Left, Right, Windows }

public enum ViewMode { List, Icons, Columns, Gallery }

/// <param name="Used">When it was last set (for dropping the least recently used); not part of equality.</param>
public sealed record FolderView(ViewMode View, SortSpec Sort, GroupBy Group)
{
    public long Used { get; init; }
    public bool Equals(FolderView? other) => other is not null && View == other.View && Sort == other.Sort && Group == other.Group;
    public override int GetHashCode() => HashCode.Combine(View, Sort, Group);
}

/// <summary>User preferences, stored as JSON in %APPDATA%\fezcode\Binder\settings.json.</summary>
public sealed class BinderSettings
{
    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    /// <summary>Binder's per-user folder, %APPDATA%\fezcode\Binder, where every fezcode app keeps its settings.</summary>
    public static string AppFolder { get; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "fezcode", "Binder");

    /// <summary>%APPDATA%\fezcode\Binder\settings.json, or BINDER_SETTINGS for test runs beside the user's own Binder.</summary>
    public static string DefaultFile { get; } = Environment.GetEnvironmentVariable("BINDER_SETTINGS") is { Length: > 0 } custom
        ? custom
        : Path.Combine(AppFolder, "settings.json");

    public WindowButtonsPosition WindowButtons { get; set; } = WindowButtonsPosition.Left;
    public string Accent { get; set; } = "#B8327A";
    public bool ShowHidden { get; set; }
    /// <summary>Show file name extensions (".txt"); off hides them, as Explorer can.</summary>
    public bool ShowExtensions { get; set; } = true;
    /// <summary>What Open in Terminal starts.</summary>
    public Shell.TerminalChoice Terminal { get; set; } = Shell.TerminalChoice.WindowsTerminal;
    /// <summary>For a Custom terminal: the command line, with {path} replaced by the folder.</summary>
    public string? TerminalCommand { get; set; }
    /// <summary>Selection boxes may start on top of items (then items can't be dragged); off: only from empty space.</summary>
    public bool BoxSelectOnItems { get; set; }
    /// <summary>Put Binder's menus in Hisashi's menubar (hoswl) when Hisashi is running.</summary>
    public bool HisashiMenubar { get; set; } = true;
    /// <summary>The preview pane on the right of the window.</summary>
    public bool ShowPreviewPane { get; set; }
    public double PreviewPaneWidth { get; set; } = 300;
    /// <summary>Icons view tile image size in DIPs.</summary>
    public double IconSize { get; set; } = 64;
    public const double MinIconSize = 32, MaxIconSize = 256;
    /// <summary>"Calculate all sizes": folders show their total size.</summary>
    public bool CalculateFolderSizes { get; set; }
    public ThemeChoice Theme { get; set; } = ThemeChoice.Dark;
    /// <summary>How much of the desktop shows through the window, 0 (solid tint) to 1 (clearest acrylic).</summary>
    public double WindowTransparency { get; set; } = 0.14;
    /// <summary>How see-through the sidebar panel is, 0 to 1.</summary>
    public double SidebarTransparency { get; set; } = 0.28;
    /// <summary>No acrylic: a plain solid window.</summary>
    public bool ReduceTransparency { get; set; }
    public ViewMode View { get; set; } = ViewMode.List;
    public SortSpec Sort { get; set; } = SortSpec.Default;
    public GroupBy GroupBy { get; set; } = GroupBy.None;

    /// <summary>Folders whose view the user changed (Finder remembers each folder's view), by folder path.</summary>
    public Dictionary<string, FolderView> FolderViews { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public const int MaxFolderViews = 500;

    /// <summary>The folder's own view if it has one, otherwise the defaults (View, Sort, GroupBy).</summary>
    public FolderView ViewFor(string folder) =>
        FolderViews.TryGetValue(Key(folder), out var v) ? v : new FolderView(View, Sort, GroupBy);

    /// <summary>Remembers a folder's view (most recent last; the least recently used is dropped past the cap).</summary>
    public void RememberView(string folder, FolderView view)
    {
        string key = Key(folder);
        FolderViews.Remove(key);
        FolderViews[key] = view with { Used = DateTime.UtcNow.Ticks + FolderViews.Count }; // strictly increasing within a burst
        if (FolderViews.Count > MaxFolderViews)
            foreach (var old in FolderViews.OrderBy(p => p.Value.Used).Take(FolderViews.Count - MaxFolderViews).Select(p => p.Key).ToList())
                FolderViews.Remove(old);
    }

    /// <summary>
    /// The view after opening a folder in a window: Columns stays Columns (it's a way of browsing through folders, as in
    /// Finder); otherwise the folder's own remembered view if it has one, else the view the window is already in.
    /// </summary>
    public static ViewMode ArrivalView(ViewMode current, ViewMode? folderOwn) =>
        current == ViewMode.Columns ? ViewMode.Columns : folderOwn ?? current;

    /// <summary>True when the folder has a remembered view of its own.</summary>
    public bool HasOwnView(string folder) => FolderViews.ContainsKey(Key(folder));

    private static string Key(string folder) => folder.Length > 3 ? folder.TrimEnd('\\') : folder;
    /// <summary>List view widths in DIPs: Name, then each <see cref="ListColumn"/> in enum order.</summary>
    public double[] ColumnWidths { get; set; } = [330, 190, 190, 100, 160, 90, 120, 90, 160, 190, 80, 260, 90, 200, 150];
    /// <summary>The List view's optional columns that are shown.</summary>
    public List<ListColumn> ListColumns { get; set; } = [.. Model.ListColumns.Default];
    public double SidebarWidth { get; set; } = 220;
    public const double MinColumnViewWidth = 140, MaxColumnViewWidth = 600;
    /// <summary>Width of each folder column in Columns view, in DIPs.</summary>
    public double ColumnViewWidth { get; set; } = 240;
    /// <summary>What typing letters in a folder does.</summary>
    public Model.TypeAheadMode TypeAhead { get; set; } = Model.TypeAheadMode.Name;
    public string? LastFolder { get; set; }
    /// <summary>A new window reopens <see cref="LastFolder"/> instead of the home folder. Off by default.</summary>
    public bool ReopenLastFolder { get; set; }
    /// <summary>Sizes in File Explorer's units (1 KB = 1024 bytes) instead of decimal ones. Off by default.</summary>
    public bool BinarySizes { get; set; }

    /// <summary>
    /// Where a window with no folder of its own opens: the last folder when <see cref="ReopenLastFolder"/> is on and
    /// it is still <paramref name="usable"/>, else <see cref="HomeFolder"/> if usable, else <paramref name="home"/>.
    /// </summary>
    public string StartFolder(string home, Func<string, bool> usable) =>
        ReopenLastFolder && LastFolder is { } last && usable(last) ? last
        : HomeFolder is { } chosen && usable(chosen) ? chosen : home;

    /// <summary>
    /// The folder new windows (and Win+E) open, chosen in Settings > General; null = the user's home folder.
    /// May be a virtual place such as <c>binder:thispc</c>.
    /// </summary>
    public string? HomeFolder { get; set; }

    /// <summary>Records the folder a window now shows, only while <see cref="ReopenLastFolder"/> is on: off, nothing is kept.</summary>
    public void NoteFolder(string folder)
    {
        if (ReopenLastFolder) LastFolder = folder;
    }

    /// <summary>Turns reopening on (remembering <paramref name="current"/>) or off (forgetting the saved folder).</summary>
    public void SetReopenLastFolder(bool on, string? current)
    {
        ReopenLastFolder = on;
        LastFolder = on ? current : null;
    }
    /// <summary>Servers (SFTP) are on. Off by default: while off, Binder loads no SSH code and makes no connections.</summary>
    public bool ServersEnabled { get; set; }
    /// <summary>Thumbnails for pictures on servers: Binder downloads them (up to 10 MB each) to draw them. Off by default.</summary>
    public bool ServerThumbnails { get; set; }
    /// <summary>Saved servers (Settings > Servers), kept while Servers are off. No secrets.</summary>
    public List<Remote.ServerEntry> Servers { get; set; } = [];

    /// <summary>The saved server a location is on: same host (any case) and port, and the same user when both name one.</summary>
    public Remote.ServerEntry? FindServer(Remote.RemoteLocation where) => Servers.FirstOrDefault(s =>
        string.Equals(s.Host, where.Host, StringComparison.OrdinalIgnoreCase) && s.Port == where.Port
        && (s.User is null || where.User is null || s.User == where.User));

    /// <summary>The root of a saved server, as a location.</summary>
    public static Remote.RemoteLocation RootOf(Remote.ServerEntry s) => new(s.User, s.Host, s.Port, "/");

    /// <summary>Sidebar favorites in order; null = the defaults (Applications, Desktop, Documents, Downloads).</summary>
    public List<string>? Favorites { get; set; }
    /// <summary>Folders pinned to the sidebar's Pinned section, in order.</summary>
    public List<string> Pinned { get; set; } = [];
    /// <summary>Built-in sidebar entries the user turned off (by path: Recents, drives, tags…).</summary>
    public List<string> HiddenSidebarItems { get; set; } = [];
    /// <summary>Searches kept in the sidebar.</summary>
    public List<Sidebar.SavedSearch> SavedSearches { get; set; } = [];
    /// <summary>x, y, width, height in physical pixels.</summary>
    public int[]? WindowBounds { get; set; }

    public static BinderSettings Load(string file)
    {
        try
        {
            if (!File.Exists(file)) return new BinderSettings();
            var s = JsonSerializer.Deserialize<BinderSettings>(File.ReadAllText(file), Json) ?? new BinderSettings();
            var defaults = new BinderSettings().ColumnWidths;
            s.ColumnWidths = s.ColumnWidths switch
            {
                { Length: var n } w when n == defaults.Length => w,
                // Before the column picker: Name, Date Modified, Size, Kind.
                [var name, var modified, var size, var kind] => [name, modified, defaults[2], size, kind, .. defaults[5..]],
                // Before the media columns: keep the six widths, add the rest.
                // Older layouts: keep the widths there are, add the newer columns' defaults.
                { Length: 6 or 9 } w => [.. w, .. defaults[w.Length..]],
                _ => defaults,
            };
            s.ListColumns = [.. Model.ListColumns.Normalize(s.ListColumns)];
            s.WindowTransparency = Unit(s.WindowTransparency, 0.14);
            s.SidebarTransparency = Unit(s.SidebarTransparency, 0.28);
            s.IconSize = double.IsFinite(s.IconSize) ? Math.Clamp(s.IconSize, MinIconSize, MaxIconSize) : 64;
            // JSON gives an ordinal dictionary; paths compare case-insensitively.
            s.FolderViews = new Dictionary<string, FolderView>(s.FolderViews ?? [], StringComparer.OrdinalIgnoreCase);
            s.Pinned ??= [];
            s.HiddenSidebarItems ??= [];
            s.SavedSearches ??= [];
            s.Sort ??= SortSpec.Default;
            s.ColumnViewWidth = double.IsFinite(s.ColumnViewWidth) ? Math.Clamp(s.ColumnViewWidth, MinColumnViewWidth, MaxColumnViewWidth) : 240;
            return s;
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return new BinderSettings();
        }
    }

    private static double Unit(double value, double fallback) => double.IsFinite(value) ? Math.Clamp(value, 0, 1) : fallback;

    public void Save(string file)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        string temp = file + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(this, Json));
        File.Move(temp, file, overwrite: true);
    }
}
