using System.Globalization;

namespace Binder.Core.Formatting;

/// <summary>Finder-style modified dates: "Today at 09:15", "23 Nov 2026 at 12:56".</summary>
public static class DateFormatter
{
    public static string Modified(DateTime local, DateTime now, CultureInfo c)
    {
        string time = local.ToString(c.DateTimeFormat.ShortTimePattern, c);
        if (local.Date == now.Date) return "Today at " + time;
        if (local.Date == now.Date.AddDays(-1)) return "Yesterday at " + time;
        return local.ToString("d MMM yyyy", c) + " at " + time;
    }
}
