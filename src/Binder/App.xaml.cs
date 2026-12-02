using Binder.Background;
using Binder.Core.Polish;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;

namespace Binder;

public partial class App : Application
{
    private readonly List<MainWindow> windows = [];
    private DispatcherQueue? ui;
    private IDisposable? pipeServer;
    private TrayIcon? tray;
    private WinEHook? winE;
    private bool background;

    internal static new App Current => (App)Application.Current;

    internal static Binder.Core.Settings.BinderSettings Settings { get; } =
        Binder.Core.Settings.BinderSettings.Load(Binder.Core.Settings.BinderSettings.DefaultFile);

    /// <summary>One pipe per user session, so another user's Binder is never reached.</summary>
    internal static string PipeName { get; } = $"Binder.Instance.{Environment.UserName}.{System.Diagnostics.Process.GetCurrentProcess().SessionId}";

    /// <summary>Unexpected exceptions are written here so a crash can be diagnosed.</summary>
    internal static string CrashLog { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Binder", "crash.log");

    public App()
    {
        InitializeComponent();
        // Background mode keeps running with no windows; the app quits explicitly.
        DispatcherShutdownMode = DispatcherShutdownMode.OnExplicitShutdown;
        UnhandledException += (_, e) => Log("XAML", e.Exception);
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Log("AppDomain", e.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, e) => { Log("Task", e.Exception); e.SetObserved(); };
    }

    internal static void Log(string source, Exception? e)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(CrashLog)!);
            File.AppendAllText(CrashLog, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {source}: {e}{Environment.NewLine}{Environment.NewLine}");
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        // Unpackaged apps get the raw command line through Environment, not args.Arguments.
        string[] cli = Environment.GetCommandLineArgs().Skip(1).ToArray();
        bool startInBackground = cli.Contains("--background", StringComparer.OrdinalIgnoreCase);
        if (cli.Contains("--restore-explorer", StringComparer.OrdinalIgnoreCase))
        {
            // Used by the uninstaller: stop a running Binder (it holds the install folder), undo "Open folders
            // with Binder", and quit.
            if (InstancePipe.TrySend(PipeName, "--quit", TimeSpan.FromMilliseconds(500))) WaitForOtherInstances(TimeSpan.FromSeconds(5));
            new DefaultFileManager().Restore();
            Exit();
            return;
        }
        string? path = cli.FirstOrDefault(a => !a.StartsWith("--", StringComparison.Ordinal));

        // A Binder already running in the background opens the window instantly; this process just hands over.
        if (InstancePipe.TrySend(PipeName, startInBackground ? "--background" : path ?? "", TimeSpan.FromMilliseconds(250)))
        {
            Exit();
            return;
        }

        ui = DispatcherQueue.GetForCurrentThread();
        pipeServer = new InstancePipe(PipeName).Serve(received => ui.TryEnqueue(() =>
        {
            if (received == "--quit") Quit();
            else if (received == "--background") { if (new DefaultFileManager().IsEnabled) SetBackgroundMode(true); }
            else OpenWindow(received.Length == 0 ? null : received);
        }));

        if (startInBackground) SetBackgroundMode(true);
        else OpenWindow(path);
    }

    private static void WaitForOtherInstances(TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        int me = Environment.ProcessId;
        while (DateTime.UtcNow < deadline && System.Diagnostics.Process.GetProcessesByName("Binder").Any(p => p.Id != me))
            Thread.Sleep(100);
    }

    internal void OpenWindow(string? path)
    {
        // Control Panel, This PC and other virtual shell folders arrive as ::{CLSID} or shell: names when Binder
        // opens folders; Binder can't show those, so File Explorer does.
        if (path is not null && (path.TrimStart('"').StartsWith("::", StringComparison.Ordinal) || path.StartsWith("shell:", StringComparison.OrdinalIgnoreCase)))
        {
            try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", path.Trim('"')) { UseShellExecute = false })?.Dispose(); }
            catch (System.ComponentModel.Win32Exception) { }
            if (windows.Count == 0 && !background) Quit();
            return;
        }
        var window = new MainWindow(path);
        windows.Add(window);
        window.Closed += (_, _) =>
        {
            windows.Remove(window);
            if (windows.Count == 0 && !background) Quit();
        };
        window.Activate();
        BringToFront(window);
    }

    private static void BringToFront(Window window)
    {
        nint hwnd = WinRT.Interop.WindowNative.GetWindowHandle(window);
        SetForegroundWindow(hwnd);
    }

    /// <summary>Background mode: tray icon and Win+E hook; closing the last window keeps Binder running.</summary>
    internal void SetBackgroundMode(bool on)
    {
        background = on;
        if (on)
        {
            ui ??= DispatcherQueue.GetForCurrentThread();
            tray ??= new TrayIcon(() => OpenWindow(null), ShowSettings, Quit);
            winE ??= new WinEHook(() => ui.TryEnqueue(() => OpenWindow(null)));
        }
        else
        {
            tray?.Dispose(); tray = null;
            winE?.Dispose(); winE = null;
        }
    }

    private void ShowSettings()
    {
        if (windows.Count == 0) OpenWindow(null);
        var window = windows[^1];
        BringToFront(window);
        _ = window.ShowSettingsAsync();
    }

    private bool quitting;

    internal void Quit()
    {
        if (quitting) return;
        quitting = true;
        tray?.Dispose(); tray = null;
        winE?.Dispose(); winE = null;
        pipeServer?.Dispose();
        foreach (var w in windows.ToList()) w.Close();
        Exit();
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool SetForegroundWindow(nint hwnd);
}
