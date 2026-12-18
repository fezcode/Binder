using System.Globalization;
using Binder.Core.Formatting;
using Binder.Core.Sidebar;

namespace Binder.Core.Places;

/// <summary>How full a drive feels: decides its colour and its line on the This PC page.</summary>
public enum DriveMood { Roomy, Cozy, Snug, Full }

/// <summary>One ready drive for the This PC page: its sizes, and the friendlier ways of saying them.</summary>
public sealed record DriveUsage(string Root, string Title, string Kind, DriveType Type, string Format, long Total, long Free)
{
    /// <summary>A drive Explorer would offer to eject (<see cref="Binder.Core.Shell.DriveEject.CanEject"/>).</summary>
    public bool Ejectable { get; init; }

    public long Used => Math.Max(0, Total - Free);

    /// <summary>0 (empty) to 1 (full); 0 for a drive that reports no size.</summary>
    public double UsedFraction => Total <= 0 ? 0 : Math.Clamp((double)Used / Total, 0, 1);

    public DriveMood Mood => MoodOf(UsedFraction);

    /// <summary>Under half is roomy, under three quarters cozy, under 90% snug, then full.</summary>
    public static DriveMood MoodOf(double usedFraction) => usedFraction switch
    {
        < 0.5 => DriveMood.Roomy,
        < 0.75 => DriveMood.Cozy,
        < 0.9 => DriveMood.Snug,
        _ => DriveMood.Full,
    };

    public static string MoodLine(DriveMood mood) => mood switch
    {
        DriveMood.Roomy => "Plenty of room to stretch out",
        DriveMood.Cozy => "Comfortably lived in",
        DriveMood.Snug => "Getting snug in here",
        _ => "Bursting at the seams",
    };

    /// <summary>
    /// What the free space would hold, most relatable first: photos (4 MB), songs (8 MB), HD films (4 GB) and
    /// big games (60 GB). Kinds that wouldn't fit even once are left out; a full drive gets one honest line.
    /// </summary>
    public static IReadOnlyList<string> Equivalents(long freeBytes, CultureInfo c)
    {
        var lines = new List<string>();
        void Add(long each, string one, string many)
        {
            long n = freeBytes / each;
            if (n >= 1) lines.Add($"Fits about {Round(n).ToString("N0", c)} more {(n == 1 ? one : many)}");
        }
        Add(4_000_000, "photo", "photos");
        Add(8_000_000, "song", "songs");
        Add(4_000_000_000, "HD film", "HD films");
        Add(60_000_000_000, "big game", "big games");
        if (lines.Count == 0) lines.Add("Not even room for one more photo");
        return lines;
    }

    /// <summary>Two significant figures: "about 31,000 photos", not "31,482".</summary>
    private static long Round(long n)
    {
        if (n < 100) return n;
        long scale = (long)Math.Pow(10, Math.Floor(Math.Log10(n)) - 1);
        return n / scale * scale;
    }

    /// <summary>"118.20 GB free of 476.34 GB".</summary>
    public string FreeOfTotal(CultureInfo c) => $"{SizeFormatter.FreeSpace(Free, c)} free of {SizeFormatter.FreeSpace(Total, c)}";

    /// <summary>"3 drives · 512.00 GB free of 1.82 TB".</summary>
    public static string Summary(IReadOnlyList<DriveUsage> drives, CultureInfo c) =>
        drives.Count == 0 ? "No drives are ready"
        : $"{drives.Count} {(drives.Count == 1 ? "drive" : "drives")} · {SizeFormatter.FreeSpace(drives.Sum(d => d.Free), c)} free of {SizeFormatter.FreeSpace(drives.Sum(d => d.Total), c)}";

    /// <summary>Every ready drive, titled like the sidebar ("Local Disk (C:)").</summary>
    public static IReadOnlyList<DriveUsage> ReadAll()
    {
        var drives = new List<DriveUsage>();
        foreach (var d in DriveInfo.GetDrives())
        {
            try
            {
                if (!d.IsReady) continue;
                bool ejectable = Binder.Core.Shell.DriveEject.CanEject(d.Name);
                string kind = d.DriveType switch
                {
                    DriveType.Fixed when ejectable => "External Disk",
                    DriveType.Removable => "Removable Disk",
                    DriveType.Network => "Network Drive",
                    DriveType.CDRom => "CD Drive",
                    _ => "Local Disk",
                };
                drives.Add(new DriveUsage(d.Name, SidebarModel.DriveTitle(d.Name, d.VolumeLabel), kind, d.DriveType, d.DriveFormat, d.TotalSize, d.AvailableFreeSpace) { Ejectable = ejectable });
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
        return drives;
    }
}
