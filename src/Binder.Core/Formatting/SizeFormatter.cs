using System.Globalization;

namespace Binder.Core.Formatting;

/// <summary>Sizes. Finder-style decimal units by default (1 KB = 1000 bytes); with <see cref="Binary"/> (Settings >
/// General > Sizes) File Explorer's units instead: 1 KB = 1024 bytes, still labelled KB/MB/GB/TB, and free space cut
/// (not rounded) to two decimals the way Explorer shows it, so the numbers match Explorer's.</summary>
public static class SizeFormatter
{
    private static readonly string[] Names = ["KB", "MB", "GB", "TB", "PB"];

    /// <summary>The app-wide choice, set from <c>BinderSettings.BinarySizes</c>. Tests pass <c>binary</c> explicitly.</summary>
    public static bool Binary { get; set; }

    public static string Item(long? bytes, bool isFolder, CultureInfo c) => Item(bytes, isFolder, c, Binary);

    public static string Item(long? bytes, bool isFolder, CultureInfo c, bool binary)
    {
        if (isFolder || bytes is null) return "--";
        long b = bytes.Value;
        double k = binary ? 1024.0 : 1000.0;
        if (b == 0) return "Zero bytes";
        if (b == 1) return "1 byte";
        if (b < k) return b.ToString("N0", c) + " bytes";

        double kb = Math.Round(b / k);
        if (kb < 1000) return kb.ToString("0", c) + " KB";

        double v = b / (k * k);
        int unit = 1;
        while (Math.Round(v, 1) >= 1000 && unit < Names.Length - 1) { v /= k; unit++; }
        return Math.Round(v, 1).ToString("0.#", c) + " " + Names[unit];
    }

    public static string FreeSpace(long bytes, CultureInfo c) => FreeSpace(bytes, c, Binary);

    public static string FreeSpace(long bytes, CultureInfo c, bool binary)
    {
        double k = binary ? 1024.0 : 1000.0;
        double v = bytes / (k * k);
        int unit = 1;
        while (v >= 1000 && unit < Names.Length - 1) { v /= k; unit++; }
        if (binary) v = Math.Floor(v * 100 + 1e-9) / 100;
        return v.ToString("0.00", c) + " " + Names[unit];
    }
}
