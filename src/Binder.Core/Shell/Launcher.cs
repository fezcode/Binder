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
