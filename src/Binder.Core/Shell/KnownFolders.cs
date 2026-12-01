using System.Runtime.InteropServices;
using static Binder.Core.Shell.NativeMethods;

namespace Binder.Core.Shell;

/// <summary>The user's real Desktop/Documents/Downloads locations (they can be redirected, e.g. into OneDrive).</summary>
public static class KnownFolders
{
    public static string Desktop => Get("B4BFCC3A-DB2C-424C-B029-7FE99A87C641", Environment.SpecialFolder.DesktopDirectory);
    public static string Documents => Get("FDD39AD0-238F-46AF-ADB4-6C85480369C7", Environment.SpecialFolder.MyDocuments);
    public static string Downloads => Get("374DE290-123F-4565-9164-39C4925E467B", null);
    public static string Programs => Get("A77F5D77-2E2B-44C3-A6A2-ABA601054A51", Environment.SpecialFolder.Programs);
    public static string Home => Get("5E6C858F-0E22-4760-9AFE-EA3317B67173", Environment.SpecialFolder.UserProfile);

    public static string? OneDrive =>
        Environment.GetEnvironmentVariable("OneDrive") is { Length: > 0 } p && Directory.Exists(p) ? p : null;

    private static string Get(string id, Environment.SpecialFolder? fallback)
    {
        var guid = new Guid(id);
        if (SHGetKnownFolderPath(ref guid, 0, 0, out nint raw) == 0)
        {
            try { return Marshal.PtrToStringUni(raw)!; }
            finally { CoTaskMemFree(raw); }
        }
        return fallback is { } f
            ? Environment.GetFolderPath(f)
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
    }
}
