namespace Binder.Core.Settings;

public enum ThemeChoice { Dark, Light, System }

/// <summary>Which of Windows' high-contrast colours a Binder colour takes when high contrast is on.</summary>
public enum ContrastRole { Window, WindowText, Highlight, HighlightText, GrayText, ButtonFace, ButtonText, Hotlight }

/// <summary>
/// Binder's own colours for each theme, by brush key (BinderTheme.xaml defines the brushes; switching theme
/// recolours them in place). Dark follows the reference Finder screenshot; Light follows Finder's light look.
/// </summary>
public static class ThemePalette
{
    public static bool IsDark(ThemeChoice choice, bool systemIsDark) =>
        choice == ThemeChoice.Dark || (choice == ThemeChoice.System && systemIsDark);

    public static IReadOnlyDictionary<string, string> For(bool dark) => dark ? Dark : Light;

    /// <summary>
    /// Under a Windows high-contrast theme every Binder colour comes from the system's contrast colours instead,
    /// so text and selection keep the contrast the user chose.
    /// </summary>
    public static IReadOnlyDictionary<string, ContrastRole> HighContrastRoles { get; } = new Dictionary<string, ContrastRole>
    {
        ["WindowBackground"] = ContrastRole.Window,
        ["ContentBackground"] = ContrastRole.Window,
        ["SidebarBackground"] = ContrastRole.Window,
        ["SidebarBorder"] = ContrastRole.WindowText,
        ["SidebarSelected"] = ContrastRole.Highlight,
        ["SidebarHover"] = ContrastRole.Window,
        ["PillBackground"] = ContrastRole.ButtonFace,
        ["PillBorder"] = ContrastRole.ButtonText,
        ["PillHover"] = ContrastRole.Window,
        ["RowBand"] = ContrastRole.Window,
        ["RowHover"] = ContrastRole.Window,
        ["TileSelected"] = ContrastRole.Highlight,
        ["Divider"] = ContrastRole.WindowText,
        ["PrimaryText"] = ContrastRole.WindowText,
        ["SecondaryText"] = ContrastRole.WindowText,
        ["HeaderText"] = ContrastRole.WindowText,
        ["DisabledText"] = ContrastRole.GrayText,
        ["DetailText"] = ContrastRole.WindowText,
        ["InactiveButtonFill"] = ContrastRole.GrayText,
        ["ButtonBackgroundPointerOver"] = ContrastRole.Highlight,
        ["ButtonBackgroundPressed"] = ContrastRole.Highlight,
        ["ButtonForeground"] = ContrastRole.ButtonText,
        ["ButtonForegroundPointerOver"] = ContrastRole.HighlightText,
        ["ButtonForegroundPressed"] = ContrastRole.HighlightText,
        ["ButtonForegroundDisabled"] = ContrastRole.GrayText,
        ["ColumnBackground"] = ContrastRole.Window,
        ["CardBackground"] = ContrastRole.Window,
        ["PopupBackground"] = ContrastRole.Window,
        ["PopupBorder"] = ContrastRole.WindowText,
        ["SecondaryButton"] = ContrastRole.ButtonFace,
        ["DangerBrush"] = ContrastRole.Highlight,
        ["GaugeRoomy"] = ContrastRole.Highlight,
        ["GaugeCozy"] = ContrastRole.Highlight,
        ["GaugeSnug"] = ContrastRole.Highlight,
        ["GaugeTrack"] = ContrastRole.GrayText,
        ["BannerBackground"] = ContrastRole.Window,
        ["BannerBorder"] = ContrastRole.WindowText,
        ["TagDotStroke"] = ContrastRole.WindowText,
        ["Grip"] = ContrastRole.WindowText,
        ["CloudSynced"] = ContrastRole.Hotlight,
        ["PrefsBackground"] = ContrastRole.Window,
        ["PrefsBand"] = ContrastRole.Window,
        ["PrefsScrim"] = ContrastRole.Window,
        // Not in the light/dark tables (they don't change with the theme) but must follow high contrast.
        ["AccentBrush"] = ContrastRole.Highlight,
        ["SelectedText"] = ContrastRole.HighlightText,
    };

    /// <summary>
    /// The text colour for a selected row on <paramref name="accentHex"/>: white, or near-black when the accent is so
    /// light (a custom pale yellow, say) that white text would be hard to read (relative luminance over 0.45).
    /// </summary>
    public static string TextOn(string accentHex)
    {
        if (accentHex is not { Length: 7 } || accentHex[0] != '#'
            || !uint.TryParse(accentHex.AsSpan(1), System.Globalization.NumberStyles.HexNumber, null, out uint rgb)) return "#FFFFFF";
        static double Channel(uint c) { double s = c / 255.0; return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4); }
        double l = 0.2126 * Channel((rgb >> 16) & 0xFF) + 0.7152 * Channel((rgb >> 8) & 0xFF) + 0.0722 * Channel(rgb & 0xFF);
        // Only clearly light colours switch: Binder's own accents (blue, graphite…) keep white text, as macOS does.
        return l > 0.45 ? "#1D1D1F" : "#FFFFFF";
    }

    public static IReadOnlyDictionary<string, string> Dark { get; } = new Dictionary<string, string>
    {
        ["WindowBackground"] = "#1C1C1E",
        ["ContentBackground"] = "#1E1E20",
        ["SidebarBackground"] = "#2A2A2D",
        ["SidebarBorder"] = "#3A3A3D",
        ["SidebarSelected"] = "#3A3A3C",
        ["SidebarHover"] = "#323235",
        ["PillBackground"] = "#2C2C2E",
        ["PillBorder"] = "#3A3A3D",
        ["PillHover"] = "#38383B",
        ["RowBand"] = "#29292C",
        ["RowHover"] = "#323236",
        ["TileSelected"] = "#48484D",
        ["Divider"] = "#333336",
        ["PrimaryText"] = "#EBEBF0",
        ["SecondaryText"] = "#98989F",
        ["HeaderText"] = "#A1A1A6",
        ["DisabledText"] = "#5A5A5F",
        ["DetailText"] = "#A3A3A8",
        ["InactiveButtonFill"] = "#4A4A4D",
        ["ButtonBackgroundPointerOver"] = "#38383B",
        ["ButtonBackgroundPressed"] = "#303033",
        ["ButtonForeground"] = "#EBEBF0",
        ["ButtonForegroundPointerOver"] = "#FFFFFF",
        ["ButtonForegroundPressed"] = "#D0D0D6",
        ["ButtonForegroundDisabled"] = "#5A5A5F",
        ["ColumnBackground"] = "#222225",
        ["CardBackground"] = "#202023",
        ["PopupBackground"] = "#2C2C2E",
        ["PopupBorder"] = "#3A3A3D",
        ["SecondaryButton"] = "#3A3A3D",
        ["DangerBrush"] = "#E5484D",
        ["GaugeRoomy"] = "#30D158",
        ["GaugeCozy"] = "#0A84FF",
        ["GaugeSnug"] = "#FF9F0A",
        ["GaugeTrack"] = "#3A3A3D",
        ["BannerBackground"] = "#3A2A2E",
        ["BannerBorder"] = "#6A3A44",
        ["TagDotStroke"] = "#1E1E20",
        ["Grip"] = "#50FFFFFF",
        ["CloudSynced"] = "#30D158",
        ["PrefsBackground"] = "#2A2A2D",
        ["PrefsBand"] = "#232326",
        ["PrefsScrim"] = "#73000000",
    };

    public static IReadOnlyDictionary<string, string> Light { get; } = new Dictionary<string, string>
    {
        ["WindowBackground"] = "#F6F6F7",
        ["ContentBackground"] = "#FFFFFF",
        ["SidebarBackground"] = "#E6E6E9",
        ["SidebarBorder"] = "#D2D2D7",
        ["SidebarSelected"] = "#D9D9DE",
        ["SidebarHover"] = "#E0E0E5",
        ["PillBackground"] = "#FFFFFF",
        ["PillBorder"] = "#D5D5DA",
        ["PillHover"] = "#EDEDF0",
        ["RowBand"] = "#EDEDF0",
        ["RowHover"] = "#E4E4E9",
        ["TileSelected"] = "#D3D3D9",
        ["Divider"] = "#E1E1E5",
        ["PrimaryText"] = "#1D1D1F",
        ["SecondaryText"] = "#6E6E73",
        ["HeaderText"] = "#6E6E73",
        ["DisabledText"] = "#B0B0B5",
        ["DetailText"] = "#6E6E73",
        ["InactiveButtonFill"] = "#CFCFD3",
        ["ButtonBackgroundPointerOver"] = "#E3E3E8",
        ["ButtonBackgroundPressed"] = "#D8D8DD",
        ["ButtonForeground"] = "#1D1D1F",
        ["ButtonForegroundPointerOver"] = "#000000",
        ["ButtonForegroundPressed"] = "#3A3A3C",
        ["ButtonForegroundDisabled"] = "#B0B0B5",
        ["ColumnBackground"] = "#FFFFFF",
        ["CardBackground"] = "#FFFFFF",
        ["PopupBackground"] = "#FFFFFF",
        ["PopupBorder"] = "#D5D5DA",
        ["SecondaryButton"] = "#E5E5EA",
        ["DangerBrush"] = "#D93A3F",
        ["GaugeRoomy"] = "#28A745",
        ["GaugeCozy"] = "#007AFF",
        ["GaugeSnug"] = "#E08600",
        ["GaugeTrack"] = "#E0E0E5",
        ["BannerBackground"] = "#FDECEE",
        ["BannerBorder"] = "#F2B8BF",
        ["TagDotStroke"] = "#FFFFFF",
        ["Grip"] = "#40000000",
        ["CloudSynced"] = "#248A3D",
        ["PrefsBackground"] = "#F2F2F4",
        ["PrefsBand"] = "#E7E7EA",
        ["PrefsScrim"] = "#40000000",
    };
}
