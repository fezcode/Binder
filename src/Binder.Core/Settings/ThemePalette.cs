namespace Binder.Core.Settings;

public enum ThemeChoice { Dark, Light, System }

/// <summary>
/// Binder's own colours for each theme, by brush key (BinderTheme.xaml defines the brushes; switching theme
/// recolours them in place). Dark follows the reference Finder screenshot; Light follows Finder's light look.
/// </summary>
public static class ThemePalette
{
    public static bool IsDark(ThemeChoice choice, bool systemIsDark) =>
        choice == ThemeChoice.Dark || (choice == ThemeChoice.System && systemIsDark);

    public static IReadOnlyDictionary<string, string> For(bool dark) => dark ? Dark : Light;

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
        ["BannerBackground"] = "#3A2A2E",
        ["BannerBorder"] = "#6A3A44",
        ["TagDotStroke"] = "#1E1E20",
        ["Grip"] = "#50FFFFFF",
        ["CloudSynced"] = "#30D158",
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
        ["BannerBackground"] = "#FDECEE",
        ["BannerBorder"] = "#F2B8BF",
        ["TagDotStroke"] = "#FFFFFF",
        ["Grip"] = "#40000000",
        ["CloudSynced"] = "#248A3D",
    };
}
