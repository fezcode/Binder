namespace Binder.Core.Places;

/// <summary>
/// Mark-of-the-Web: files taken out of a downloaded archive carry its Zone.Identifier, as Explorer does, so
/// SmartScreen, Office Protected View and the script hosts still warn when they are opened.
/// </summary>
internal static class MarkOfTheWeb
{
    /// <summary>The archive's Zone.Identifier stream, or null when it has none (made locally, or on FAT).</summary>
    public static string? Read(string archive)
    {
        try { return File.ReadAllText(archive + ":Zone.Identifier"); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException) { return null; }
    }

    /// <summary>Marks a file downloaded from a server as coming from the internet (zone 3), like a browser download.</summary>
    public static void MarkDownloaded(string file, string? from)
    {
        try { File.WriteAllText(file + ":Zone.Identifier", "[ZoneTransfer]\r\nZoneId=3\r\n" + (from is null ? "" : $"HostUrl={from}\r\n")); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException) { /* FAT and the like keep no streams */ }
    }

    public static void Copy(string archive, IEnumerable<string> files)
    {
        if (Read(archive) is not { } zone) return;
        foreach (var file in files)
        {
            try { File.WriteAllText(file + ":Zone.Identifier", zone); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException) { }
        }
    }

    /// <summary>Marks every file under <paramref name="folder"/>.</summary>
    public static void CopyToFolder(string archive, string folder) =>
        Copy(archive, Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories));
}
