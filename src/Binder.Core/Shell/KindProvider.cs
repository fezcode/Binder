using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using static Binder.Core.Shell.NativeMethods;

namespace Binder.Core.Shell;

public interface IKindProvider
{
    string KindOf(string name, bool isFolder);
}

/// <summary>Type names from the Windows shell ("Text Document"), cached per extension.</summary>
public sealed class KindProvider : IKindProvider
{
    private readonly ConcurrentDictionary<string, string> cache = new(StringComparer.OrdinalIgnoreCase);

    public string KindOf(string name, bool isFolder)
    {
        if (isFolder) return "Folder";
        string ext = Path.GetExtension(name);
        if (string.IsNullOrEmpty(ext) || ext == ".") return "File";
        return cache.GetOrAdd(ext, static e =>
        {
            var info = new SHFILEINFOW();
            nint ok = SHGetFileInfoW("x" + e, FILE_ATTRIBUTE_NORMAL, ref info, (uint)Marshal.SizeOf<SHFILEINFOW>(),
                SHGFI_TYPENAME | SHGFI_USEFILEATTRIBUTES);
            return ok != 0 && !string.IsNullOrWhiteSpace(info.szTypeName)
                ? info.szTypeName
                : e.TrimStart('.').ToUpperInvariant() + " File";
        });
    }
}
