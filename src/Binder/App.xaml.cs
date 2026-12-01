using Microsoft.UI.Xaml;

namespace Binder;

public partial class App : Application
{
    private MainWindow? window;

    public App() => InitializeComponent();

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        // Unpackaged apps get the raw command line through Environment, not args.Arguments.
        string[] cli = Environment.GetCommandLineArgs();
        string? startFolder = cli.Length > 1 ? cli[1] : null;
        window = new MainWindow(startFolder);
        window.Activate();
    }
}
