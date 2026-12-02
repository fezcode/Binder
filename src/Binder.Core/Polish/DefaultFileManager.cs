using Microsoft.Win32;

namespace Binder.Core.Polish;

/// <summary>
/// "Open folders with Binder": registers Binder as the default verb for folders, drives and directories,
/// and starts Binder in the background at sign-in (for Win+E). Current-user registry only; <see cref="Restore"/>
/// undoes every change and puts back whatever default verb was there before.
/// </summary>
public sealed class DefaultFileManager(
    string classesRoot = @"Software\Classes",
    string runKey = @"Software\Microsoft\Windows\CurrentVersion\Run",
    string savedKey = @"Software\Fezcode\Binder\SavedDefaults")
{
    private const string Verb = "BinderOpen";
    private const string RunValue = "Binder";
    private const string NoPrevious = "<none>";
    private static readonly string[] Classes = ["Directory", "Drive", "Folder"];

    public bool IsEnabled
    {
        get
        {
            using var shell = Registry.CurrentUser.OpenSubKey($@"{classesRoot}\Folder\shell");
            return shell?.GetValue("") as string == Verb;
        }
    }

    public void Enable(string exePath)
    {
        using var saved = Registry.CurrentUser.CreateSubKey(savedKey);
        foreach (var cls in Classes)
        {
            using var shell = Registry.CurrentUser.CreateSubKey($@"{classesRoot}\{cls}\shell");
            string? previous = shell.GetValue("") as string;
            if (previous != Verb && saved.GetValue(cls) is null) saved.SetValue(cls, previous ?? NoPrevious);
            using (var verb = shell.CreateSubKey(Verb))
            {
                verb.SetValue("", "Open in Binder");
                using var command = verb.CreateSubKey("command");
                command.SetValue("", $"\"{exePath}\" \"%V\"");
            }
            shell.SetValue("", Verb);
        }
        using var run = Registry.CurrentUser.CreateSubKey(runKey);
        run.SetValue(RunValue, $"\"{exePath}\" --background");
    }

    public void Restore()
    {
        using var saved = Registry.CurrentUser.OpenSubKey(savedKey, writable: true);
        foreach (var cls in Classes)
        {
            using var shell = Registry.CurrentUser.OpenSubKey($@"{classesRoot}\{cls}\shell", writable: true);
            if (shell is null) continue;
            shell.DeleteSubKeyTree(Verb, throwOnMissingSubKey: false);
            if (shell.GetValue("") as string == Verb)
            {
                string? previous = saved?.GetValue(cls) as string;
                if (previous is null || previous == NoPrevious) shell.DeleteValue("", throwOnMissingValue: false);
                else shell.SetValue("", previous);
            }
            saved?.DeleteValue(cls, throwOnMissingValue: false);
        }
        using var run = Registry.CurrentUser.OpenSubKey(runKey, writable: true);
        run?.DeleteValue(RunValue, throwOnMissingValue: false);
        if (saved is { ValueCount: 0, SubKeyCount: 0 })
        {
            saved.Close();
            Registry.CurrentUser.DeleteSubKey(savedKey, throwOnMissingSubKey: false);
        }
    }
}
