namespace Binder.Core.Tests;

/// <summary>A throwaway folder tree under %TEMP% that deletes itself.</summary>
public sealed class TempTree : IDisposable
{
    public string Root { get; } = Path.Combine(Path.GetTempPath(), "binder-tests", Guid.NewGuid().ToString("N"));

    public TempTree() => Directory.CreateDirectory(Root);

    public string Dir(string relPath)
    {
        string p = Path.Combine(Root, relPath);
        Directory.CreateDirectory(p);
        return p;
    }

    public string File(string relPath, int bytes = 0, DateTime? modified = null)
    {
        string p = Path.Combine(Root, relPath);
        Directory.CreateDirectory(Path.GetDirectoryName(p)!);
        System.IO.File.WriteAllBytes(p, new byte[bytes]);
        if (modified is { } m) System.IO.File.SetLastWriteTime(p, m);
        return p;
    }

    public void Dispose()
    {
        try
        {
            foreach (var f in Directory.EnumerateFileSystemEntries(Root, "*", SearchOption.AllDirectories))
                System.IO.File.SetAttributes(f, FileAttributes.Normal);
            Directory.Delete(Root, true);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
