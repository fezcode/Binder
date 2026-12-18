namespace Binder.Core.Remote;

/// <summary>The read-only copies Binder downloads to open server files (<c>%TEMP%\Binder\Remote\&lt;random&gt;</c>).</summary>
public static class RemoteTemp
{
    public static string Root => Path.Combine(Path.GetTempPath(), "Binder", "Remote");

    /// <summary>Removes copies older than <paramref name="age"/>. Anything still open (or otherwise stuck) stays for next time.</summary>
    public static void CleanOld(string root, TimeSpan age, DateTime nowUtc)
    {
        if (!Directory.Exists(root)) return;
        foreach (var dir in new DirectoryInfo(root).EnumerateDirectories())
        {
            try
            {
                if (nowUtc - dir.LastWriteTimeUtc < age) continue;
                foreach (var f in dir.EnumerateFiles("*", SearchOption.AllDirectories)) f.Attributes &= ~FileAttributes.ReadOnly;
                dir.Delete(recursive: true);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* in use: next start */ }
        }
    }
}
