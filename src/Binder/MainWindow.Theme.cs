using System.Globalization;
using System.Runtime.InteropServices;
using Binder.Core.Settings;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using WinRT.Interop;

namespace Binder;

/// <summary>
/// Light, dark or system theme, and how see-through the window and sidebar are. Binder's brushes are shared
/// app-wide, so <see cref="ApplyPalette"/> recolours them once; each window then sets its own XAML theme,
/// backdrop and title-bar mode in <see cref="ApplyWindowTheme"/>.
/// </summary>
public sealed partial class MainWindow
{
    private static readonly Windows.UI.ViewManagement.UISettings SystemColors = new();

    /// <summary>Windows' app mode: dark when the system background colour is dark.</summary>
    internal static bool SystemIsDark()
    {
        var bg = SystemColors.GetColorValue(Windows.UI.ViewManagement.UIColorType.Background);
        return bg.R + bg.G + bg.B < 384;
    }

    internal static bool IsDarkTheme(BinderSettings s) => ThemePalette.IsDark(s.Theme, SystemIsDark());

    /// <summary>Recolours every Binder brush for the chosen theme and sets the sidebar's see-through amount.</summary>
    internal static void ApplyPalette(BinderSettings s)
    {
        var resources = Application.Current.Resources;
        foreach (var (key, hex) in ThemePalette.For(IsDarkTheme(s)))
            if (resources.TryGetValue(key, out var value) && value is SolidColorBrush brush) brush.Color = Parse(hex);
        if (resources.TryGetValue("SidebarBackground", out var sidebar) && sidebar is SolidColorBrush sb)
            sb.Opacity = s.ReduceTransparency ? 1 : 1 - s.SidebarTransparency;
    }

    /// <summary>This window's XAML theme, acrylic backdrop (or a solid colour) and dark/light frame.</summary>
    internal void ApplyWindowTheme()
    {
        bool dark = IsDarkTheme(settings);
        Root.RequestedTheme = dark ? ElementTheme.Dark : ElementTheme.Light;
        var window = (SolidColorBrush)Application.Current.Resources["WindowBackground"];
        if (!settings.ReduceTransparency && DesktopAcrylicController.IsSupported())
        {
            if (SystemBackdrop is BinderBackdrop backdrop) backdrop.Update(window.Color, settings.WindowTransparency);
            else SystemBackdrop = new BinderBackdrop(window.Color, settings.WindowTransparency);
            Root.Background = null;
        }
        else
        {
            SystemBackdrop = null;
            Root.Background = window;
        }
        int immersiveDark = dark ? 1 : 0;
        DwmSetWindowAttribute(WindowNative.GetWindowHandle(this), 20, ref immersiveDark, sizeof(int)); // DWMWA_USE_IMMERSIVE_DARK_MODE
    }

    private static Windows.UI.Color Parse(string hex)
    {
        string h = hex.TrimStart('#');
        uint v = uint.Parse(h, NumberStyles.HexNumber);
        return h.Length == 8
            ? Windows.UI.Color.FromArgb((byte)(v >> 24), (byte)(v >> 16), (byte)(v >> 8), (byte)v)
            : Windows.UI.Color.FromArgb(255, (byte)(v >> 16), (byte)(v >> 8), (byte)v);
    }
}
