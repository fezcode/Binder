using Binder.Core.Polish;

namespace Binder;

/// <summary>
/// The entry point (replaces the XAML-generated one). A launch first offers its folder to the Binder already running
/// and exits if that one takes it, before WinUI starts: double-clicking a folder, "binder ." or a browser's "show in
/// folder" then cost a fraction of a second, instead of starting the whole UI framework only to hand over.
/// </summary>
public static class Program
{
    /// <summary>One pipe per user session, so another user's Binder is never reached.
    /// BINDER_INSTANCE (optional) gives a test run its own instance, apart from the user's.</summary>
    internal static string PipeName { get; } =
        $"Binder.Instance.{Environment.UserName}.{System.Diagnostics.Process.GetCurrentProcess().SessionId}{Environment.GetEnvironmentVariable("BINDER_INSTANCE")}";

    /// <summary>How long a hand-off may take: the running instance's first window after a cold start can take
    /// several seconds, and only a truly hung instance should make a new launch start a second Binder.</summary>
    internal static readonly TimeSpan HandOffWait = TimeSpan.FromSeconds(20);

    /// <summary>Set once this process has offered its request: it is never sent twice (that opened duplicate windows).</summary>
    internal static bool HandOffTried { get; private set; }

    internal static string[] CommandLine => Environment.GetCommandLineArgs().Skip(1).ToArray();

    /// <summary>What a launch asks the running Binder for: "--background", or a folder (full path; may be empty).</summary>
    internal static string HandOffMessage(string[] cli)
    {
        if (cli.Contains("--background", StringComparer.OrdinalIgnoreCase)) return "--background";
        string? path = cli.FirstOrDefault(a => !a.StartsWith("--", StringComparison.Ordinal));
        // The running instance has a different working directory: send a full path.
        if (path is not null && !path.StartsWith("::", StringComparison.Ordinal) && !path.Contains(':') && !path.StartsWith(@"\\", StringComparison.Ordinal))
        {
            try { path = Path.GetFullPath(path); } catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException) { }
        }
        return path ?? "";
    }

    /// <summary>
    /// Offers <paramref name="message"/> to the running Binder. Retries only while no instance has it (it may still
    /// be starting its pipe); once one has it, waits for it to act however slow a cold start is, and never sends it
    /// twice. False: start on our own (no instance, it declined, or it stayed hung for <see cref="HandOffWait"/>).
    /// </summary>
    internal static bool TryHandOff(string message)
    {
        HandOffTried = true;
        var until = DateTime.UtcNow + TimeSpan.FromSeconds(3);
        while (true)
        {
            var sent = InstancePipe.Send(PipeName, message, TimeSpan.FromMilliseconds(1500), HandOffWait);
            if (sent == HandOff.Done) return true;
            if (sent is HandOff.Unconfirmed or HandOff.Declined || DateTime.UtcNow >= until) return false;
            Thread.Sleep(100);
        }
    }

    [STAThread]
    static void Main(string[] args)
    {
        string[] cli = CommandLine;
        bool maintenance = cli.Any(a => a.Equals("--restore-explorer", StringComparison.OrdinalIgnoreCase)
                                        || a.Equals("--add-to-path", StringComparison.OrdinalIgnoreCase)
                                        || a.Equals("--remove-from-path", StringComparison.OrdinalIgnoreCase));
        // A running Binder owns this mutex: hand over without starting WinUI at all.
        if (!maintenance && Mutex.TryOpenExisting($"Local\\{PipeName}", out var running))
        {
            running.Dispose();
            if (TryHandOff(HandOffMessage(cli))) return;
        }

        WinRT.ComWrappersSupport.InitializeComWrappers();
        Microsoft.UI.Xaml.Application.Start(_ =>
        {
            var context = new Microsoft.UI.Dispatching.DispatcherQueueSynchronizationContext(Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread());
            SynchronizationContext.SetSynchronizationContext(context);
            new App();
        });
    }
}
