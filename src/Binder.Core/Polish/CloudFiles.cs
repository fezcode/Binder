namespace Binder.Core.Polish;

/// <summary>OneDrive's three states, as Explorer's Status column shows them.</summary>
public enum CloudState { None, OnlineOnly, OnDevice, AlwaysOnDevice }

/// <summary>Online-only cloud files (OneDrive "available when online"): reading their content downloads them.</summary>
public static class CloudFiles
{
    private const FileAttributes RecallOnDataAccess = (FileAttributes)0x00400000;
    private const FileAttributes Pinned = (FileAttributes)0x00080000;

    private static readonly string[] SyncRoots = new[] { "OneDrive", "OneDriveConsumer", "OneDriveCommercial" }
        .Select(Environment.GetEnvironmentVariable)
        .Where(p => !string.IsNullOrWhiteSpace(p))
        .Select(p => p!.TrimEnd('\\') + "\\")
        .Distinct(StringComparer.OrdinalIgnoreCase)
        .ToArray();

    /// <summary>True for paths inside a OneDrive folder (where files have a sync state).</summary>
    public static bool InSyncRoot(string path) => SyncRoots.Any(r => path.StartsWith(r, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Online only (a placeholder, anywhere), always kept on this device (pinned), or on this device; files outside
    /// a sync folder have no state.
    /// </summary>
    public static CloudState State(FileAttributes attributes, bool inSyncRoot)
    {
        if (attributes.HasFlag(FileAttributes.Directory)) return CloudState.None;
        if ((attributes & (FileAttributes.Offline | RecallOnDataAccess)) != 0) return CloudState.OnlineOnly;
        if (!inSyncRoot) return CloudState.None;
        return attributes.HasFlag(Pinned) ? CloudState.AlwaysOnDevice : CloudState.OnDevice;
    }

    /// <summary>The item's state read from disk (metadata only, nothing is downloaded).</summary>
    public static CloudState StateOf(string path)
    {
        try { return State(File.GetAttributes(path), InSyncRoot(path)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { return CloudState.None; }
    }

    /// <summary>True when opening the file's data would download it, so previews and thumbnails must not read it.</summary>
    public static bool IsOnlineOnly(string path)
    {
        try
        {
            var attributes = File.GetAttributes(path);
            return (attributes & (FileAttributes.Offline | RecallOnDataAccess)) != 0;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { return false; }
    }
}
