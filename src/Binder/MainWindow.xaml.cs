using Binder.Core.Settings;
using Microsoft.UI.Xaml;

namespace Binder;

public sealed partial class MainWindow : Window
{
    private readonly BinderSettings settings = BinderSettings.Load(BinderSettings.DefaultFile);
    private readonly string? startArgument;

    public MainWindow(string? startArgument)
    {
        this.startArgument = startArgument;
        InitializeComponent();
        ConfigureChrome();
        // Window.Close() (our red button) does not raise AppWindow.Closing, so save on both paths.
        AppWindow.Closing += (_, _) => RememberBounds();
        Closed += (_, _) =>
        {
            RememberBounds();
            SaveSettings();
        };
    }

    private void SaveSettings()
    {
        try { settings.Save(BinderSettings.DefaultFile); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* settings are a convenience */ }
    }
}
