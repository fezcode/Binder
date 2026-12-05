using Binder.Core.Settings;
using Microsoft.UI.Xaml;

namespace Binder;

public sealed partial class MainWindow : Window
{
    // Shared by every window, so one window saving never erases another's changes (favorites, view…).
    private readonly BinderSettings settings = App.Settings;
    private readonly string? startArgument;

    public MainWindow(string? startArgument)
    {
        this.startArgument = startArgument;
        InitializeComponent();
        ConfigureChrome();
        ConfigureSidebar();
        ConfigureToolbar();
        ConfigureFileList();
        ConfigurePreviewPane();
        ConfigureIconSize();
        ConfigureAccessibility();
        ConfigureMarquee();
        ConfigurePathBar();
        ConfigureKeyboard();
        ConfigureOperations();
        ConfigureViews();
        menubarReady = true;
        NavigateTo(StartFolder());
        // Window.Close() (our red button) does not raise AppWindow.Closing, so save on both paths.
        AppWindow.Closing += (_, _) => RememberBounds();
        Closed += (_, _) =>
        {
            RememberBounds();
            SaveSettings();
        };
    }

    /// <summary>A path given on the command line, else the last folder, else the user's home folder.</summary>
    private string StartFolder()
    {
        if (startArgument is { } arg)
        {
            string trimmed = arg.Trim().Trim('"');
            if (Binder.Core.Places.Location.IsVirtual(trimmed)) return trimmed; // binder:recycle, \\server …
            if (trimmed.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) && File.Exists(trimmed)) return Path.GetFullPath(trimmed);
            if (File.Exists(trimmed)) return Path.GetDirectoryName(Path.GetFullPath(trimmed))!;
            if (Binder.Core.Model.Locations.TryNormalize(trimmed) is { } dir) return dir;
        }
        if (settings.LastFolder is { } last && (Directory.Exists(last) || Binder.Core.Places.Location.IsVirtual(last))) return last;
        return Binder.Core.Shell.KnownFolders.Home;
    }

    private void SaveSettings()
    {
        try { settings.Save(BinderSettings.DefaultFile); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* settings are a convenience */ }
    }
}
