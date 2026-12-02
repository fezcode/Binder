using Binder.Core.Model;
using Binder.Core.Operations;
using Binder.Core.Shell;

namespace Binder.Core.Places;

/// <summary>The Recycle Bin as a list: original names, where they came from, when they were deleted.</summary>
public static class RecycleView
{
    private static readonly KindProvider Kinds = new();

    /// <remarks>Each row's Path is the item's $R data path, which identifies its record (<see cref="RecycleBin.FindByData"/>).</remarks>
    public static ReadResult Read()
    {
        var entries = new List<FileEntry>();
        foreach (var item in RecycleBin.All())
        {
            bool folder = Directory.Exists(item.DataPath);
            long? size = null;
            if (!folder)
            {
                try { size = new FileInfo(item.DataPath).Length; }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            }
            string name = Path.GetFileName(item.OriginalPath);
            entries.Add(new FileEntry(item.DataPath, name, folder, size, item.DeletedUtc.ToLocalTime(),
                Kinds.KindOf(name, folder), false, Detail: $"Deleted from {Path.GetDirectoryName(item.OriginalPath)}"));
        }
        return new ReadResult(entries, ReadStatus.Ok);
    }
}
