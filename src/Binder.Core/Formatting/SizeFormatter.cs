using System.Globalization;

namespace Binder.Core.Formatting;

/// <summary>Finder-style sizes: decimal units (1 KB = 1000 bytes).</summary>
public static class SizeFormatter
{
    private static readonly string[] Units = ["KB", "MB", "GB", "TB", "PB"];

    public static string Item(long? bytes, bool isFolder, CultureInfo c)
    {
        if (isFolder || bytes is null) return "--";
        long b = bytes.Value;
        if (b == 0) return "Zero bytes";
        if (b == 1) return "1 byte";
        if (b < 1000) return b.ToString("N0", c) + " bytes";

        double kb = Math.Round(b / 1000.0);
        if (kb < 1000) return kb.ToString("0", c) + " KB";

        double v = b / 1_000_000.0;
        int unit = 1;
        while (Math.Round(v, 1) >= 1000 && unit < Units.Length - 1) { v /= 1000; unit++; }
        return Math.Round(v, 1).ToString("0.#", c) + " " + Units[unit];
    }

    public static string FreeSpace(long bytes, CultureInfo c)
    {
        double v = bytes / 1_000_000.0;
        int unit = 1;
        while (v >= 1000 && unit < Units.Length - 1) { v /= 1000; unit++; }
        return v.ToString("0.00", c) + " " + Units[unit];
    }
}
