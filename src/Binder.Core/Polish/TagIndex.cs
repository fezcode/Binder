using System.Text.Json;
using Binder.Core.Model;
using Binder.Core.Shell;

namespace Binder.Core.Polish;

/// <summary>
/// Where tagged items are, so the sidebar's Tags can list them. The tags themselves live in each item's
/// <c>:Binder.Tags</c> stream (the truth); this is only a list of paths to look at, filled in whenever Binder
/// writes tags or shows a tagged item, and pruned when a listed item is gone or no longer tagged. Items
/// tagged and then moved by another program show up again once Binder lists them in their new folder.
/// </summary>
public sealed class TagIndex
{
    private readonly string file;
    private readonly object gate = new();
    private readonly HashSet<string> paths = new(StringComparer.OrdinalIgnoreCase);

    public TagIndex(string file)
    {
        this.file = file;
        try
        {
            if (File.Exists(file) && JsonSerializer.Deserialize<List<string>>(File.ReadAllText(file)) is { } saved)
                paths.UnionWith(saved.Where(p => !string.IsNullOrWhiteSpace(p)));
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException) { }
    }

    /// <summary>tags.json beside the settings file.</summary>
    public static TagIndex Default { get; } = new(Path.Combine(
        Path.GetDirectoryName(Settings.BinderSettings.DefaultFile)!, "tags.json"));

    public IReadOnlyCollection<string> Paths { get { lock (gate) return paths.ToList(); } }

    /// <summary>Notes an item's current tags: tagged items are remembered, untagged ones forgotten.</summary>
    public void Record(string path, IReadOnlyList<TagColor> tags)
    {
        string item = path.TrimEnd('\\');
        lock (gate)
        {
            bool changed = tags.Count > 0 ? paths.Add(item) : paths.Remove(item);
            if (changed) Save();
        }
    }

    /// <summary>Every remembered item that still carries <paramref name="color"/>.</summary>
    public ReadResult Read(TagColor color, IKindProvider kinds)
    {
        var entries = new List<FileEntry>();
        var stale = new List<string>();
        foreach (string path in Paths)
        {
            bool isFolder = Directory.Exists(path);
            if (!isFolder && !File.Exists(path)) { stale.Add(path); continue; }
            var tags = Tags.Read(path);
            if (tags.Count == 0) { stale.Add(path); continue; }
            if (!tags.Contains(color)) continue;
            FileSystemInfo info = isFolder ? new DirectoryInfo(path) : new FileInfo(path);
            entries.Add(new FileEntry(info.FullName, info.Name, isFolder, isFolder ? null : ((FileInfo)info).Length,
                info.LastWriteTime, kinds.KindOf(info.Name, isFolder), (info.Attributes & FileAttributes.Hidden) != 0,
                Detail: $"In {Path.GetDirectoryName(info.FullName)}") { Created = info.CreationTime });
        }
        if (stale.Count > 0)
            lock (gate)
            {
                foreach (var s in stale) paths.Remove(s);
                Save();
            }
        return new ReadResult(entries, ReadStatus.Ok);
    }

    private void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            string temp = file + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(paths.Order(StringComparer.OrdinalIgnoreCase).ToList()));
            File.Move(temp, file, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
