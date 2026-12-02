using Binder.Core.Shell;

namespace Binder.Core.Polish;

/// <summary>Real thumbnails (images, videos, documents) from the Windows shell, for the Icons and Gallery views and Quick Look.</summary>
public static class Thumbnails
{
    /// <returns>The thumbnail, or the item's icon when the shell has no thumbnail for it; null if neither is available.</returns>
    public static Task<IconImage?> GetAsync(string path, int size) => IconProvider.LoadThumbnailAsync(path, size);
}
