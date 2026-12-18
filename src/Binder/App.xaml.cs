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

    /// <summary>False for test instances: they must never hook Win+E or act as the user's file manager.</summary>
    private static bool TakeoverApplies => string.IsNullOrEmpty(Environment.GetEnvironmentVariable("BINDER_INSTANCE"));

    internal static string PipeName => Program.PipeName;

    /// <summary>Unexpected exceptions are written here so a crash can be diagnosed.</summary>
    internal static string CrashLog { get; } = Path.Combine(
        Binder.Core.Settings.BinderSettings.AppFolder, "crash.log");

    public App()
    {
        InitializeComponent();
        Binder.Core.Formatting.SizeFormatter.Binary = Settings.BinarySizes;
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
            Binder.Core.Settings.CrashLog.Append(CrashLog, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {source}: {e}{Environment.NewLine}{Environment.NewLine}");
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        // Unpackaged apps get the raw command line through Environment, not args.Arguments.
        string[] cli = Program.CommandLine;
        bool startInBackground = cli.Contains("--background", StringComparer.OrdinalIgnoreCase);
        if (cli.Contains("--restore-explorer", StringComparer.OrdinalIgnoreCase))
        {
            // Used by the uninstaller: stop a running Binder (it holds the install folder), undo "Open folders
            // with Binder", and quit.
            InstancePipe.TrySend(PipeName, "--quit", TimeSpan.FromSeconds(2)); // it exits before it can confirm
            WaitForOtherInstances(TimeSpan.FromSeconds(5));
            new DefaultFileManager().Restore();
            Exit();
            return;
        }
        // Used by the installer (fresh installs) and uninstaller: put the "binder" command on the user's PATH or take
        // it off, and quit. Settings > Terminal has the same switch.
        if (cli.Contains("--add-to-path", StringComparer.OrdinalIgnoreCase) || cli.Contains("--remove-from-path", StringComparer.OrdinalIgnoreCase))
        {
            try
            {
                var cliPath = new Binder.Core.Shell.CommandLinePath(Binder.Core.Shell.CommandLinePath.DefaultBinFolder);
                if (cli.Contains("--add-to-path", StringComparer.OrdinalIgnoreCase)) cliPath.Add(); else cliPath.Remove();
            }
            catch (Exception e) when (e is UnauthorizedAccessException or System.Security.SecurityException or IOException) { Log("path", e); }
            Exit();
            return;
        }
        string message = Program.HandOffMessage(cli);
        string? path = startInBackground || message.Length == 0 ? null : message;

        // The first Binder of this session owns the mutex and serves the pipe. Later launches hand over to it; if it
        // is still starting they retry briefly, and if it never confirms (hung) they start on their own.
        primary = new Mutex(initiallyOwned: true, $"Local\\{PipeName}", out bool isPrimary);
        // Program.Main usually handed over already (before WinUI started); this covers a Binder that took the mutex in
        // the moment between. Never a second offer from the same process.
        if (!isPrimary && !Program.HandOffTried && Program.TryHandOff(message)) { Exit(); return; }

        ui = DispatcherQueue.GetForCurrentThread();
        if (isPrimary)
        {
            pipeServer = new InstancePipe(PipeName).Serve(OnHandOff);
            // Files opened from archives in earlier sessions are no longer needed.
            _ = Task.Run(() => Binder.Core.Places.ZipReader.CleanTemp(Binder.Core.Places.ZipReader.TempRoot, TimeSpan.FromDays(1)));
            // Items a closed or crashed Binder left under temporary names mid-rename go back to their names.
            _ = Task.Run(Binder.Core.Operations.RenameJournal.RecoverAll);
            // Read-only copies of server files opened in earlier sessions.
            _ = Task.Run(() => Binder.Core.Remote.RemoteTemp.CleanOld(Binder.Core.Remote.RemoteTemp.Root, TimeSpan.FromDays(1), DateTime.UtcNow));
        }
        // An address without a user signs in as the saved server's user: the same server however it was typed.
        Binder.Core.Remote.RemoteLocation.UserFor = where => Settings.FindServer(where)?.User
            ?? (Settings.ServersEnabled ? Binder.Core.Remote.SshConfig.Load(Binder.Core.Remote.SshConfig.DefaultFile).Resolve(where.Host)?.User : null);
        // Whether this Windows' tar can write 7z is probed once (it runs tar.exe); do it now, not when a menu opens.
        _ = Task.Run(() => Binder.Core.Places.Archives.CanCreate(Binder.Core.Places.ArchiveFormat.SevenZip));
        {
        }

        MainWindow.ApplyPalette(Settings);
        // "System" follows Windows' light/dark switch while Binder runs, and every theme follows high contrast being
        // turned on or off (both raise ColorValuesChanged, off the UI thread; AccessibilitySettings' own event
        // can't be subscribed to in an unpackaged app).
        bool wasHighContrast = MainWindow.HighContrast;
        systemColors.ColorValuesChanged += (_, _) => ui.TryEnqueue(() =>
        {
            bool highContrast = MainWindow.HighContrast;
            if (Settings.Theme == Binder.Core.Settings.ThemeChoice.System || highContrast || highContrast != wasHighContrast) ApplyTheme();
            wasHighContrast = highContrast;
        });

        StartMenubar();
        // While "Open folders with Binder" is on, the primary Binder always runs the tray icon and the Win+E hook,
        // however it was started: an installer or "Quit" ends the --background one from sign-in, and a Binder opened
        // by hand afterwards must take over, or Win+E goes back to File Explorer until the next sign-in. Test
        // instances (BINDER_INSTANCE) never hook the user's Win+E.
        bool takeover = isPrimary && TakeoverApplies && new DefaultFileManager().IsEnabled;
        // Test instances can't be the user's file manager, but BINDER_TEST_SPARE lets one run windowless (no tray
        // icon, no Win+E hook) with its spare window ("1") or without ("0"), to measure the first window's speed.
        if (startInBackground && isPrimary && !TakeoverApplies && Environment.GetEnvironmentVariable("BINDER_TEST_SPARE") is "1" or "0")
        {
            background = true;
            if (Environment.GetEnvironmentVariable("BINDER_TEST_SPARE") == "1") ScheduleSpareWindow();
            return;
        }
        if (startInBackground && !takeover) { Exit(); return; } // the installer's restart when there is nothing to run
        if (takeover) SetBackgroundMode(true);
        if (!startInBackground) OpenWindow(path);
    }

    // ---- Hisashi's menubar (hoswl) -------------------------------------------------------------------

    private Binder.Core.Polish.HoswlClient? menubar;
    private MainWindow? activeWindow;

    /// <summary>One client for the whole app (Hisashi matches windows by process id; Binder is one process).</summary>
    private void StartMenubar()
    {
        string version = typeof(App).Assembly.GetName().Version?.ToString(3) ?? "";
        menubar = new Binder.Core.Polish.HoswlClient("com.fezcode.binder", "Binder", version);
        // Clicks arrive on a pool thread; Hisashi has already brought the window forward.
        menubar.Clicked += id => ui?.TryEnqueue(() => (activeWindow ?? windows.LastOrDefault())?.RunMenubarCommand(id));
        if (!Settings.HisashiMenubar) menubar.SetEnabled(false);
        menubar.Start();
    }

    /// <summary>The settings switch: off keeps the connection but shows nothing in Hisashi's bar.</summary>
    internal void SetMenubarEnabled(bool on)
    {
        Settings.HisashiMenubar = on;
        menubar?.SetEnabled(on);
    }

    /// <summary>A window became active: the bar shows its state.</summary>
    internal void WindowActivated(MainWindow window)
    {
        activeWindow = window;
        RefreshMenubar(window);
    }

    /// <summary>Sends the window's menus when it's the active one (identical menus aren't sent again).</summary>
    internal void RefreshMenubar(MainWindow window)
    {
        if (menubar is null || (activeWindow is not null && activeWindow != window)) return;
        try { menubar.SetMenus(window.BuildMenubar()); }
        catch (ArgumentException e) { Log("Menubar", e); } // a menu Hisashi would reject: never send it
    }

    private readonly Windows.UI.ViewManagement.UISettings systemColors = new();

    /// <summary>Re-applies theme and transparency settings to Binder's brushes and every open window.</summary>
    /// <summary>A file operation in <paramref name="from"/> changed these folders; every other window showing one refreshes.</summary>
    internal void FoldersChanged(IReadOnlyCollection<string> folders, MainWindow from)
    {
        foreach (var w in windows.ToList())
            if (w != from) w.RefreshIfShowing(folders);
    }

    /// <summary>The Binder window showing this XAML root (a modal is owned by it), if it is still open.</summary>
    internal MainWindow? WindowFor(XamlRoot root) => windows.FirstOrDefault(w => w.Content?.XamlRoot == root);

    /// <summary>The window a modal shown on this XAML root sits over: a Binder window or one's Settings window.</summary>
    internal Window? OwnerFor(XamlRoot root) =>
        (Window?)WindowFor(root) ?? windows.Select(w => w.PrefsWindow).FirstOrDefault(p => p?.Content?.XamlRoot == root);

    /// <summary>Servers were turned on/off or the saved list changed: every window updates its sidebar.</summary>
    internal void ServersChanged()
    {
        foreach (var w in windows.ToList()) w.OnServersChanged();
    }

    /// <summary>Settings > General > Sizes changed: every window shows its sizes again in the new units.</summary>
    internal void SizesChanged()
    {
        Binder.Core.Formatting.SizeFormatter.Binary = Settings.BinarySizes;
        foreach (var w in windows.ToList()) w.Reload();
    }

    /// <summary>The window the user last used (where a server's sign-in questions appear).</summary>
    internal MainWindow? ActiveWindow => activeWindow ?? windows.LastOrDefault();

    internal void ApplyTheme()
    {
        MainWindow.ApplyPalette(Settings);
        foreach (var w in windows) w.ApplyWindowTheme();
        spare?.ApplyWindowTheme();
    }

    private Mutex? primary;

    private static TimeSpan HandOffWait => Program.HandOffWait;

    /// <summary>A later launch's request (pool thread): confirmed only once the UI thread has acted on it.</summary>
    private bool OnHandOff(string received)
    {
        var done = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        bool queued = ui!.TryEnqueue(() =>
        {
            try
            {
                if (received == "--quit") Quit();
                else if (received == "--background") { if (new DefaultFileManager().IsEnabled) SetBackgroundMode(true); }
                else OpenWindow(received.Length == 0 ? null : received);
                done.TrySetResult(true);
            }
            catch (Exception e) { Log("HandOff", e); done.TrySetResult(false); }
        });
        return queued && done.Task.Wait(HandOffWait) && done.Task.Result;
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
        MainWindow window;
        if (spare is { } ready)
        {
            spare = null;
            window = ready;
            window.PrepareToShow(path);
        }
        else window = new MainWindow(path);
        windows.Add(window);
        window.Activated += (_, e) => { if (e.WindowActivationState != WindowActivationState.Deactivated) WindowActivated(window); };
        window.Closed += (_, _) =>
        {
            windows.Remove(window);
            if (activeWindow == window) activeWindow = windows.LastOrDefault();
            if (activeWindow is not null) RefreshMenubar(activeWindow);
            if (windows.Count == 0 && !background) Quit();
        };
        window.Activate();
        BringToFront(window);
    }

    private MainWindow? spare;

    /// <summary>
    /// In background mode with no window open, builds one hidden window a few seconds after start-up (off the
    /// critical moment of signing in), so loading WinUI, XAML and the first folder from a cold disk happens before
    /// anyone asks. Used once; later windows start warm anyway.
    /// </summary>
    private void ScheduleSpareWindow()
    {
        if (spare is not null || windows.Count > 0 || ui is null) return;
        var timer = ui.CreateTimer();
        timer.Interval = TimeSpan.FromSeconds(4);
        timer.IsRepeating = false;
        timer.Tick += (_, _) =>
        {
            if (!background || spare is not null || windows.Count > 0 || quitting) return;
            try { spare = new MainWindow(null); } // never activated: no taskbar button, nothing on screen
            catch (Exception e) { Log("spare window", e); spare = null; }
        };
        timer.Start();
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
            ScheduleSpareWindow();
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
        menubar?.Dispose(); menubar = null; // says bye: Hisashi's bar drops Binder at once
        foreach (var w in windows.ToList()) w.Close();
        spare?.Close();
        spare = null;
        Exit();
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool SetForegroundWindow(nint hwnd);
}
