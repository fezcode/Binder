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
        var culture = System.Globalization.CultureInfo.CurrentCulture;
        var entries = DriveUsage.ReadAll().Select(d => new FileEntry(d.Root, d.Title, true, null,
            LastWrite(d.Root), d.Kind, false, Detail: d.FreeOfTotal(culture))).ToList();
        return new ReadResult(entries, ReadStatus.Ok);
    }

    private static DateTime LastWrite(string root)
    {
        try { return new DirectoryInfo(root).LastWriteTime; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return default; }
    }
}
