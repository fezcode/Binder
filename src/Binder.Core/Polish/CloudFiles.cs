namespace Binder.Core.Polish;

/// <summary>Online-only cloud files (OneDrive "available when online"): reading their content downloads them.</summary>
public static class CloudFiles
{
    private const FileAttributes RecallOnDataAccess = (FileAttributes)0x00400000;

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
