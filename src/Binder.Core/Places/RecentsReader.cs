using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;
using Binder.Core.Model;
using Binder.Core.Shell;

namespace Binder.Core.Places;

/// <summary>Recents: the files Windows lists as recently used (shortcuts in the user's Recent folder).</summary>
public static class RecentsReader
{
    private static readonly KindProvider Kinds = new();

    public static ReadResult Read(int max = 200) =>
        Read(Environment.GetFolderPath(Environment.SpecialFolder.Recent), max);

    /// <summary>Targets of the shortcuts in <paramref name="recentFolder"/>, newest first; vanished targets skipped.</summary>
    public static ReadResult Read(string recentFolder, int max)
    {
        if (!Directory.Exists(recentFolder)) return new ReadResult([], ReadStatus.Ok);
        var entries = new List<FileEntry>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var shortcuts = new DirectoryInfo(recentFolder).EnumerateFiles("*.lnk").OrderByDescending(f => f.LastWriteTimeUtc);
        foreach (var lnk in shortcuts)
        {
            if (entries.Count >= max) break;
            if (Resolve(lnk.FullName) is not { } target || !seen.Add(target)) continue;
            bool folder = Directory.Exists(target);
            if (!folder && !File.Exists(target)) continue; // the file was deleted or moved since
            long? size = null;
            if (!folder)
            {
                try { size = new FileInfo(target).Length; }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            }
            string name = Path.GetFileName(target.TrimEnd('\\'));
            entries.Add(new FileEntry(target, name.Length > 0 ? name : target, folder, size, lnk.LastWriteTime,
                Kinds.KindOf(name, folder), false, Detail: $"In {Path.GetDirectoryName(target.TrimEnd('\\'))}"));
        }
        return new ReadResult(entries, ReadStatus.Ok);
    }

    /// <summary>The path a .lnk points to, or null.</summary>
    public static string? Resolve(string lnkPath)
    {
        object? link = null;
        try
        {
            link = Activator.CreateInstance(Type.GetTypeFromCLSID(ShellLinkClsid, throwOnError: true)!)!;
            ((IPersistFile)link).Load(lnkPath, 0);
            var sb = new StringBuilder(1024);
            ((IShellLinkW)link).GetPath(sb, sb.Capacity, 0, 0x4 /* SLGP_RAWPATH */);
            string path = Environment.ExpandEnvironmentVariables(sb.ToString());
            return path.Length > 0 ? path : null;
        }
        catch (Exception e) when (e is COMException or FileNotFoundException or UnauthorizedAccessException or ArgumentException) { return null; }
        finally { if (link is not null) Marshal.ReleaseComObject(link); }
    }

    /// <summary>Writes a shortcut (tests use it to build a fake Recent folder).</summary>
    internal static void CreateShortcut(string lnkPath, string target)
    {
        object link = Activator.CreateInstance(Type.GetTypeFromCLSID(ShellLinkClsid, throwOnError: true)!)!;
        try
        {
            ((IShellLinkW)link).SetPath(target);
            ((IPersistFile)link).Save(lnkPath, true);
        }
        finally { Marshal.ReleaseComObject(link); }
    }

    private static readonly Guid ShellLinkClsid = new("00021401-0000-0000-c000-000000000046");

    [ComImport, Guid("000214f9-0000-0000-c000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellLinkW
    {
        void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder file, int cch, nint findData, uint flags);
        void GetIDList(out nint pidl);
        void SetIDList(nint pidl);
        void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder name, int cch);
        void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string name);
        void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder dir, int cch);
        void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string dir);
        void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder args, int cch);
        void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string args);
        void GetHotkey(out short hotkey);
        void SetHotkey(short hotkey);
        void GetShowCmd(out int showCmd);
        void SetShowCmd(int showCmd);
        void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder path, int cch, out int index);
        void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string path, int index);
        void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string path, uint reserved);
        void Resolve(nint hwnd, uint flags);
        void SetPath([MarshalAs(UnmanagedType.LPWStr)] string file);
    }
}
