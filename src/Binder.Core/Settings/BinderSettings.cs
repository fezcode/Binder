using System.Text.Json;
using System.Text.Json.Serialization;
using Binder.Core.Model;

namespace Binder.Core.Settings;

public enum WindowButtonsPosition { Left, Right }

public enum ViewMode { List, Icons, Columns, Gallery }

/// <summary>User preferences, stored as JSON in %LOCALAPPDATA%\Binder\settings.json.</summary>
public sealed class BinderSettings
{
    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    /// <summary>%LOCALAPPDATA%\Binder\settings.json, or BINDER_SETTINGS for test runs beside the user's own Binder.</summary>
    public static string DefaultFile { get; } = Environment.GetEnvironmentVariable("BINDER_SETTINGS") is { Length: > 0 } custom
        ? custom
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Binder", "settings.json");

    public WindowButtonsPosition WindowButtons { get; set; } = WindowButtonsPosition.Left;
    public string Accent { get; set; } = "#B8327A";
    public bool ShowHidden { get; set; }
    public ThemeChoice Theme { get; set; } = ThemeChoice.Dark;
    /// <summary>How much of the desktop shows through the window, 0 (solid tint) to 1 (clearest acrylic).</summary>
    public double WindowTransparency { get; set; } = 0.14;
    /// <summary>How see-through the sidebar panel is, 0 to 1.</summary>
    public double SidebarTransparency { get; set; } = 0.28;
    /// <summary>No acrylic: a plain solid window.</summary>
    public bool ReduceTransparency { get; set; }
    public ViewMode View { get; set; } = ViewMode.List;
    public SortSpec Sort { get; set; } = SortSpec.Default;
    /// <summary>List view widths in DIPs: Name, then each <see cref="ListColumn"/> in enum order.</summary>
    public double[] ColumnWidths { get; set; } = [330, 190, 190, 100, 160, 90];
    /// <summary>The List view's optional columns that are shown.</summary>
    public List<ListColumn> ListColumns { get; set; } = [.. Model.ListColumns.Default];
    public double SidebarWidth { get; set; } = 220;
    public const double MinColumnViewWidth = 140, MaxColumnViewWidth = 600;
    /// <summary>Width of each folder column in Columns view, in DIPs.</summary>
    public double ColumnViewWidth { get; set; } = 240;
    public string? LastFolder { get; set; }
    /// <summary>Sidebar favorites in order; null = the defaults (Applications, Desktop, Documents, Downloads).</summary>
    public List<string>? Favorites { get; set; }
    /// <summary>Folders pinned to the sidebar's Pinned section, in order.</summary>
    public List<string> Pinned { get; set; } = [];
    /// <summary>Built-in sidebar entries the user turned off (by path: Recents, drives, tags…).</summary>
    public List<string> HiddenSidebarItems { get; set; } = [];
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
                [var name, var modified, var size, var kind] => [name, modified, defaults[2], size, kind, defaults[5]],
                _ => defaults,
            };
            s.ListColumns = [.. Model.ListColumns.Normalize(s.ListColumns)];
            s.WindowTransparency = Unit(s.WindowTransparency, 0.14);
            s.SidebarTransparency = Unit(s.SidebarTransparency, 0.28);
            s.Pinned ??= [];
            s.HiddenSidebarItems ??= [];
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
