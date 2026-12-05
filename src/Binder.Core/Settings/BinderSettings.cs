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
    public ViewMode View { get; set; } = ViewMode.List;
    public SortSpec Sort { get; set; } = SortSpec.Default;
    /// <summary>Name, Date Modified, Size, Kind — in DIPs.</summary>
    public double[] ColumnWidths { get; set; } = [330, 190, 100, 160];
    public double SidebarWidth { get; set; } = 220;
    public const double MinColumnViewWidth = 140, MaxColumnViewWidth = 600;
    /// <summary>Width of each folder column in Columns view, in DIPs.</summary>
    public double ColumnViewWidth { get; set; } = 240;
    public string? LastFolder { get; set; }
    /// <summary>Sidebar favorites in order; null = the defaults (Applications, Desktop, Documents, Downloads).</summary>
    public List<string>? Favorites { get; set; }
    /// <summary>x, y, width, height in physical pixels.</summary>
    public int[]? WindowBounds { get; set; }

    public static BinderSettings Load(string file)
    {
        try
        {
            if (!File.Exists(file)) return new BinderSettings();
            var s = JsonSerializer.Deserialize<BinderSettings>(File.ReadAllText(file), Json) ?? new BinderSettings();
            if (s.ColumnWidths is not { Length: 4 }) s.ColumnWidths = new BinderSettings().ColumnWidths;
            s.Sort ??= SortSpec.Default;
            s.ColumnViewWidth = double.IsFinite(s.ColumnViewWidth) ? Math.Clamp(s.ColumnViewWidth, MinColumnViewWidth, MaxColumnViewWidth) : 240;
            return s;
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return new BinderSettings();
        }
    }

    public void Save(string file)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        string temp = file + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(this, Json));
        File.Move(temp, file, overwrite: true);
    }
}
