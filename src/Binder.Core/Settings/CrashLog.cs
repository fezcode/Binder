namespace Binder.Core.Settings;

/// <summary>
/// Appends to the crash log, keeping it small: once it reaches the limit it becomes <c>crash.old.log</c> (replacing
/// the previous one) and a new log starts, so at most two logs of about <c>maxBytes</c> each are ever kept.
/// </summary>
public static class CrashLog
{
    public const long DefaultMaxBytes = 256 * 1024;

    public static void Append(string path, string entry, long maxBytes = DefaultMaxBytes)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var file = new FileInfo(path);
        if (file.Exists && file.Length >= maxBytes)
            File.Move(path, Path.ChangeExtension(path, ".old" + Path.GetExtension(path)), overwrite: true);
        File.AppendAllText(path, entry);
    }
}
