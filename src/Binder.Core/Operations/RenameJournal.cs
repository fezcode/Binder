using System.Text.Json;

namespace Binder.Core.Operations;

/// <summary>
/// While a batch rename runs, items sit under temporary names for a moment. Each batch writes a small journal
/// (original path, temporary path, new name) first and deletes it when done, so if Binder is closed or crashes
/// in between, the next start puts every such item back under its old name (or the new one if the old is taken).
/// </summary>
public static class RenameJournal
{
    private sealed record Entry(string Original, string Temp, string NewName);

    /// <summary>Journals live beside the settings (separate per batch).</summary>
    public static string Folder { get; } = Path.Combine(Path.GetDirectoryName(Settings.BinderSettings.DefaultFile)!, "rename-journals");

    public static string NewFile() => Path.Combine(Folder, $"rename-{Guid.NewGuid():N}.json");

    public static void Write(string file, IReadOnlyList<(string Original, string Temp, string NewName)> entries)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file, JsonSerializer.Serialize(entries.Select(e => new Entry(e.Original, e.Temp, e.NewName)).ToList()));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } // the rename itself still runs
    }

    public static void Delete(string file)
    {
        try { File.Delete(file); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>Puts back items a journal says were left at temporary names; returns how many. Deletes the journal.</summary>
    public static int Recover(string file)
    {
        List<Entry>? entries;
        try { entries = JsonSerializer.Deserialize<List<Entry>>(File.ReadAllText(file)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { return 0; }
        int fixedCount = 0;
        var todo = (entries ?? []).ToList();
        // An item inside a renamed folder only reappears at its recorded place once that folder is back,
        // so keep going round while anything was put back.
        for (bool progress = true; progress && todo.Count > 0;)
        {
            progress = false;
            foreach (var e in todo.ToList())
            {
                if (!Path.Exists(e.Temp)) continue;
                if (PutBack(e)) { fixedCount++; progress = true; todo.Remove(e); }
            }
        }
        Delete(file);
        return fixedCount;
    }

    private static bool PutBack(Entry e)
    {
        {
            string folder = Path.GetDirectoryName(e.Temp.TrimEnd('\\'))!;
            string back = Path.Combine(folder, Path.GetFileName(e.Original.TrimEnd('\\')));
            string forward = Path.Combine(folder, e.NewName);
            string? target = !Path.Exists(back) ? back : !Path.Exists(forward) ? forward : null;
            if (target is null) return false; // both names taken: leave it rather than overwrite anything
            try
            {
                if (Directory.Exists(e.Temp)) Directory.Move(e.Temp, target); else File.Move(e.Temp, target);
                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
        }
    }

    /// <summary>At start-up: every journal a closed or crashed Binder left behind.</summary>
    public static int RecoverAll()
    {
        if (!Directory.Exists(Folder)) return 0;
        return Directory.EnumerateFiles(Folder, "rename-*.json").ToList().Sum(Recover);
    }
}
