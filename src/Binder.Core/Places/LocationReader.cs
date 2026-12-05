using Binder.Core.Model;
using Binder.Core.Sidebar;

namespace Binder.Core.Places;

/// <summary>Reads any location — real folder, ZIP, or virtual place — into the list's entries.</summary>
public sealed class LocationReader(FolderReader folders)
{
    private static readonly Shell.KindProvider Kinds = new();

    public Task<ReadResult> ReadAsync(string location, bool showHidden, CancellationToken ct) => Location.KindOf(location) switch
    {
        LocationKind.Folder => folders.ReadAsync(location, showHidden, ct),
        LocationKind.ThisPc => Task.Run(ReadThisPc, ct),
        LocationKind.Recycle => Task.Run(RecycleView.Read, ct),
        LocationKind.Network => Task.Run(NetworkPlaces.Read, ct),
        LocationKind.Shared => Task.Run(NetworkPlaces.ReadShared, ct),
        LocationKind.Recents => Task.Run(() => RecentsReader.Read(), ct),
        LocationKind.Server => NetworkPlaces.ReadServerAsync(location, ct),
        // Search results are streamed by FileSearch, not read in one go.
        LocationKind.Search => Task.FromResult(new ReadResult([], ReadStatus.Ok)),
        LocationKind.Tag => Task.Run(() => Polish.TagIndex.Default.Read(Location.ParseTag(location)!.Value, Kinds), ct),
        LocationKind.Zip => Task.Run(() => Location.SplitZip(location) is { } z ? ZipReader.Read(z.ZipFile, z.Inner) : ReadResult.Missing, ct),
        _ => Task.FromResult(ReadResult.Failed("This place can't be shown.")),
    };

    /// <summary>Every ready drive, as folders named like the sidebar ("Local Disk (C:)").</summary>
    private static ReadResult ReadThisPc()
    {
        var entries = new List<FileEntry>();
        foreach (var d in DriveInfo.GetDrives())
        {
            try
            {
                if (!d.IsReady) continue;
                string kind = d.DriveType switch
                {
                    DriveType.Removable => "Removable Disk",
                    DriveType.Network => "Network Drive",
                    DriveType.CDRom => "CD Drive",
                    _ => "Local Disk",
                };
                entries.Add(new FileEntry(d.Name, SidebarModel.DriveTitle(d.Name, d.VolumeLabel), true, null,
                    d.RootDirectory.LastWriteTime, kind, false,
                    Detail: $"{Formatting.SizeFormatter.FreeSpace(d.AvailableFreeSpace, System.Globalization.CultureInfo.CurrentCulture)} free of {Formatting.SizeFormatter.FreeSpace(d.TotalSize, System.Globalization.CultureInfo.CurrentCulture)}"));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
        return new ReadResult(entries, ReadStatus.Ok);
    }
}
