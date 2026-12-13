using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace Binder.Core.Polish;

/// <summary>
/// Set as Desktop Wallpaper. Windows re-saves a JPEG wallpaper at 85 % quality unless the user's
/// <c>JPEGImportQuality</c> says otherwise, so it is set to 100 first: the picture is shown as it is. The fit
/// (fill, fit, span…) stays whatever the user chose in Windows.
/// </summary>
public static class Wallpaper
{
    private static readonly HashSet<string> Supported = new(StringComparer.OrdinalIgnoreCase)
        { ".jpg", ".jpeg", ".jfif", ".png", ".bmp", ".dib", ".gif", ".tif", ".tiff" };

    public const string DesktopKey = @"Control Panel\Desktop";

    public static bool CanSet(string path) => Supported.Contains(Path.GetExtension(path));

    /// <returns>Null when the wallpaper was set, else why not.</returns>
    public static string? Set(string image)
    {
        if (!CanSet(image)) return "Windows can't use this kind of picture as a wallpaper.";
        if (!File.Exists(image)) return "It no longer exists.";
        try { KeepFullQuality(DesktopKey); }
        catch (Exception e) when (e is UnauthorizedAccessException or IOException or System.Security.SecurityException) { } // the wallpaper is still worth setting
        return SystemParametersInfo(0x0014 /* SPI_SETDESKWALLPAPER */, 0, Path.GetFullPath(image), 0x01 | 0x02 /* save, tell everyone */)
            ? null
            : new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error()).Message;
    }

    /// <summary>Writes JPEGImportQuality = 100 under the user's own key (tests pass a throwaway one).</summary>
    internal static void KeepFullQuality(string subKey)
    {
        using var key = Registry.CurrentUser.CreateSubKey(subKey);
        key.SetValue("JPEGImportQuality", 100, RegistryValueKind.DWord);
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SystemParametersInfo(uint action, uint param, string value, uint flags);
}
