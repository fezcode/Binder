using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace Binder.Core.Shell;

/// <summary>
/// Puts Binder's <c>bin</c> folder (the <c>binder</c> launchers, nothing else) on the user's PATH, or takes it off.
/// Only the user's own PATH (HKCU\Environment) changes: no administrator rights, and the install folder itself never
/// goes on PATH, so its runtime DLLs can't be picked up by other programs.
/// </summary>
public sealed class CommandLinePath(string binFolder, string environmentKey = @"Environment", bool broadcast = true)
{
    /// <summary>The <c>bin</c> folder beside the running Binder.exe.</summary>
    public static string DefaultBinFolder => Path.Combine(AppContext.BaseDirectory, "bin");

    public string BinFolder { get; } = binFolder;

    public bool IsOn => Contains(Read().Value, BinFolder);

    public void Add() => Write(v => Add(v, BinFolder));

    public void Remove() => Write(v => Remove(v, BinFolder));

    private (string Value, RegistryValueKind Kind) Read()
    {
        using var key = Registry.CurrentUser.OpenSubKey(environmentKey);
        if (key?.GetValue("Path", null, RegistryValueOptions.DoNotExpandEnvironmentNames) is not string value)
            return ("", RegistryValueKind.ExpandString);
        return (value, key.GetValueKind("Path"));
    }

    private void Write(Func<string, string> change)
    {
        var (value, kind) = Read();
        string updated = change(value);
        if (updated == value) return;
        using (var key = Registry.CurrentUser.CreateSubKey(environmentKey))
            key.SetValue("Path", updated, kind == RegistryValueKind.String ? RegistryValueKind.String : RegistryValueKind.ExpandString);
        // New terminals (and Explorer, which starts them) pick up the change without signing out.
        if (broadcast) SendMessageTimeout(new IntPtr(0xFFFF), 0x001A /* WM_SETTINGCHANGE */, IntPtr.Zero, "Environment", 0x0002 /* SMTO_ABORTIFHUNG */, 2000, out _);
    }

    /// <summary>True when one of <paramref name="pathValue"/>'s entries is <paramref name="folder"/>.</summary>
    public static bool Contains(string pathValue, string folder) => Entries(pathValue).Any(e => Same(e, folder));

    /// <summary><paramref name="pathValue"/> with <paramref name="folder"/> added at the end, unless it's already there.</summary>
    public static string Add(string pathValue, string folder)
    {
        if (Contains(pathValue, folder)) return pathValue;
        string trimmed = pathValue.TrimEnd(';');
        return trimmed.Length == 0 ? folder : trimmed + ";" + folder;
    }

    /// <summary><paramref name="pathValue"/> without any entry that is <paramref name="folder"/>; other entries stay as written.</summary>
    public static string Remove(string pathValue, string folder) =>
        string.Join(";", pathValue.Split(';').Where(e => e.Trim().Length > 0 && !Same(e, folder)));

    private static IEnumerable<string> Entries(string pathValue) => pathValue.Split(';').Where(e => e.Trim().Length > 0);

    private static bool Same(string entry, string folder) =>
        string.Equals(Normal(Environment.ExpandEnvironmentVariables(entry)), Normal(folder), StringComparison.OrdinalIgnoreCase);

    private static string Normal(string p) => p.Trim().Trim('"').TrimEnd('\\', '/');

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SendMessageTimeout(IntPtr hWnd, uint msg, IntPtr wParam, string lParam, uint flags, uint timeout, out IntPtr result);
}
