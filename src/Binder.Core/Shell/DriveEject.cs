namespace Binder.Core.Shell;

/// <summary>Ejects a drive the way Explorer does: the shell's own "Eject" verb on the drive in This PC.</summary>
public static class DriveEject
{
    /// <summary>
    /// Asks Windows to eject <paramref name="root"/> ("E:\") and waits up to <paramref name="wait"/> for it to go.
    /// Returns true once the drive is gone. If something still has files open there, Windows shows its own
    /// "Problem ejecting" notice and this returns false.
    /// </summary>
    public static async Task<bool> EjectAsync(string root, TimeSpan wait)
    {
        root = root.TrimEnd('\\') + "\\";
        if (root.Length != 3 || !Directory.Exists(root)) return false;
        bool invoked = await RunOnSta(() =>
        {
            var type = Type.GetTypeFromProgID("Shell.Application");
            if (type is null) return false;
            dynamic shell = Activator.CreateInstance(type)!;
            dynamic? drives = null, item = null;
            try
            {
                drives = shell.Namespace(17 /* ssfDRIVES */);
                item = drives?.ParseName(root);
                if (item is null) return false;
                item.InvokeVerb("Eject");
                return true;
            }
            finally
            {
                foreach (object? com in new object?[] { item, drives, shell })
                    if (com is not null && System.Runtime.InteropServices.Marshal.IsComObject(com)) System.Runtime.InteropServices.Marshal.FinalReleaseComObject(com);
            }
        });
        if (!invoked) return false;
        var until = DateTime.UtcNow + wait;
        while (DateTime.UtcNow < until)
        {
            if (!IsReady(root)) return true;
            await Task.Delay(200);
        }
        return !IsReady(root);
    }

    private static bool IsReady(string root)
    {
        try { return new DriveInfo(root).IsReady; }
        catch (Exception e) when (e is IOException or ArgumentException or UnauthorizedAccessException) { return false; }
    }

    private static Task<bool> RunOnSta(Func<bool> work)
    {
        var done = new TaskCompletionSource<bool>();
        var thread = new Thread(() =>
        {
            try { done.SetResult(work()); }
            // A raw thread: anything escaping would end the whole app, so every failure is just "not ejected".
            catch (Exception) { done.TrySetResult(false); }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.IsBackground = true;
        thread.Start();
        return done.Task;
    }
}
