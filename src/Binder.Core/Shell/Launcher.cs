using System.ComponentModel;
using System.Diagnostics;

namespace Binder.Core.Shell;

/// <summary>Opens files with their default app. Returns an error message instead of throwing.</summary>
public static class Launcher
{
    public static string? Open(string path)
    {
        try
        {
            using var _ = Process.Start(new ProcessStartInfo(path)
            {
                UseShellExecute = true,
                WorkingDirectory = Path.GetDirectoryName(path) ?? "",
            });
            return null;
        }
        catch (Win32Exception e) when (e.NativeErrorCode == 1223) // the user cancelled (e.g. a UAC prompt)
        {
            return null;
        }
        catch (Exception e) when (e is Win32Exception or InvalidOperationException or FileNotFoundException)
        {
            return $"Couldn't open \"{Path.GetFileName(path)}\": {e.Message}";
        }
    }

    /// <summary>The friendly name of the app that opens this kind of file ("Notepad"), or null if none is set.</summary>
    public static string? DefaultAppName(string path)
    {
        string ext = Path.GetExtension(path);
        if (string.IsNullOrEmpty(ext)) return null;
        uint size = 0;
        const int FriendlyAppName = 4; // ASSOCSTR_FRIENDLYAPPNAME
        if (AssocQueryStringW(0x440 /* ASSOCF_NOTRUNCATE | ASSOCF_INIT_IGNOREUNKNOWN */, FriendlyAppName, ext, null, null, ref size) != 1 /* S_FALSE */ || size == 0) return null;
        var buffer = new char[size];
        if (AssocQueryStringW(0x440, FriendlyAppName, ext, null, buffer, ref size) != 0) return null;
        string name = new string(buffer, 0, (int)Math.Max(0, size - 1));
        return string.IsNullOrWhiteSpace(name) ? null : name;
    }

    [System.Runtime.InteropServices.DllImport("shlwapi.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern int AssocQueryStringW(uint flags, int str, string assoc, string? extra, char[]? output, ref uint size);

    public static string? OpenWith(string path)
    {
        try
        {
            using var _ = Process.Start(new ProcessStartInfo("rundll32.exe", $"shell32.dll,OpenAs_RunDLL {path}") { UseShellExecute = false });
            return null;
        }
        catch (Exception e) when (e is Win32Exception or InvalidOperationException)
        {
            return $"Couldn't show Open With for \"{Path.GetFileName(path)}\": {e.Message}";
        }
    }
}
