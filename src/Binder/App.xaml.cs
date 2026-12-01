using Microsoft.UI.Xaml;

namespace Binder;

public partial class App : Application
{
    private MainWindow? window;

    /// <summary>Unexpected exceptions are written here so a crash can be diagnosed.</summary>
    internal static string CrashLog { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Binder", "crash.log");

    public App()
    {
        InitializeComponent();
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
        string[] cli = Environment.GetCommandLineArgs();
        string? startFolder = cli.Length > 1 ? cli[1] : null;
        window = new MainWindow(startFolder);
        window.Activate();
    }
}
