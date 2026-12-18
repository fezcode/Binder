using System.Globalization;
using Binder.Core.Settings;

namespace Binder.Core.Tests;

public class ThemeTests
{
    [Fact]
    public void LightAndDark_DefineTheSameKeys() =>
        Assert.Equal(ThemePalette.Dark.Keys.Order(), ThemePalette.Light.Keys.Order());

    [Theory]
    [InlineData(ThemeChoice.Dark, false, true)]
    [InlineData(ThemeChoice.Dark, true, true)]
    [InlineData(ThemeChoice.Light, true, false)]
    [InlineData(ThemeChoice.System, true, true)]
    [InlineData(ThemeChoice.System, false, false)]
    public void IsDark_FollowsChoiceOrSystem(ThemeChoice choice, bool systemDark, bool expected) =>
        Assert.Equal(expected, ThemePalette.IsDark(choice, systemDark));

    [Fact]
    public void EveryColour_HasAHighContrastRole()
    {
        foreach (var key in ThemePalette.Dark.Keys)
            Assert.True(ThemePalette.HighContrastRoles.ContainsKey(key), $"no high-contrast role for {key}");
        Assert.Equal(ContrastRole.WindowText, ThemePalette.HighContrastRoles["PrimaryText"]);
        Assert.Equal(ContrastRole.Window, ThemePalette.HighContrastRoles["ContentBackground"]);
    }

    [Fact]
    public void SelectedTile_StandsOutFromHover_AndKeepsTextReadable()
    {
        foreach (var palette in new[] { ThemePalette.Dark, ThemePalette.Light })
        {
            // The Icons view's selected icon box: clearly not the hover grey, and never the accent (coloured icons on it).
            Assert.True(Contrast(palette["TileSelected"], palette["RowHover"]) >= 1.15, "selected tile vs hover");
            Assert.True(Contrast(palette["PrimaryText"], palette["TileSelected"]) >= 4.5, "text on the selected tile");
        }
        Assert.Equal(ContrastRole.Highlight, ThemePalette.HighContrastRoles["TileSelected"]);
    }

    [Fact]
    public void Text_ContrastsWithContent_InBothThemes()
    {
        foreach (var palette in new[] { ThemePalette.Dark, ThemePalette.Light })
        {
            double ratio = Contrast(palette["PrimaryText"], palette["ContentBackground"]);
            Assert.True(ratio >= 7, $"primary text contrast {ratio:F1}");
            Assert.True(Contrast(palette["SecondaryText"], palette["ContentBackground"]) >= 3);
        }
    }

    [Fact]
    public void Settings_Theme_And_Transparency_RoundTrip_AndClamp()
    {
        using var t = new TempTree();
        string file = t.File("settings.json");
        var d = new BinderSettings();
        Assert.Equal(ThemeChoice.Dark, d.Theme);
        new BinderSettings { Theme = ThemeChoice.System, WindowTransparency = 0.5, SidebarTransparency = 7, ReduceTransparency = true }.Save(file);
        var r = BinderSettings.Load(file);
        Assert.Equal(ThemeChoice.System, r.Theme);
        Assert.Equal(0.5, r.WindowTransparency);
        Assert.Equal(1, r.SidebarTransparency); // clamped to 0..1
        Assert.True(r.ReduceTransparency);
    }

    private static double Contrast(string a, string b)
    {
        double la = Luminance(a), lb = Luminance(b);
        return (Math.Max(la, lb) + 0.05) / (Math.Min(la, lb) + 0.05);
    }

    private static double Luminance(string hex)
    {
        uint v = uint.Parse(hex.TrimStart('#')[^6..], NumberStyles.HexNumber);
        double Channel(uint c) { double s = c / 255.0; return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4); }
        return 0.2126 * Channel((v >> 16) & 255) + 0.7152 * Channel((v >> 8) & 255) + 0.0722 * Channel(v & 255);
    }
}
