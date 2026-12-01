using System.Globalization;

namespace Binder.Core.Formatting;

/// <summary>The centered status line: "1 of 66 selected, 431,05 GB available".</summary>
public static class StatusText
{
    public static string Build(int selected, int total, long? freeBytes, CultureInfo c)
    {
        string head = selected > 0
            ? $"{selected.ToString("N0", c)} of {total.ToString("N0", c)} selected"
            : total == 1 ? "1 item" : $"{total.ToString("N0", c)} items";
        return freeBytes is { } free ? $"{head}, {SizeFormatter.FreeSpace(free, c)} available" : head;
    }
}
