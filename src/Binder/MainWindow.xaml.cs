using Binder.Core.Settings;
using Microsoft.UI.Xaml;

namespace Binder;

public sealed partial class MainWindow : Window
{
    // Shared by every window, so one window saving never erases another's changes (favorites, view…).
    private readonly BinderSettings settings = App.Settings;
    private string? startArgument;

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

    /// <summary>
    /// The background Binder builds one window ahead of time, hidden, so the first window after sign-in (or after an
    /// update) appears at once instead of after a cold start. Point it at its folder and current size just before
    /// showing it.
    /// </summary>
    internal void PrepareToShow(string? path)
    {
        startArgument = path;
        RestoreBounds();
        string target = StartFolder();
        if (string.Equals(target, tree.Folder, StringComparison.OrdinalIgnoreCase)) { _ = RefreshAsync(); return; } // it may have waited hours
        history = new Binder.Core.Model.NavigationHistory(); // Back must not lead to the folder it was built with
        if (tabs.Count > 0) tabs[0] = new TabState(history);
        NavigateTo(target);
    }

    /// <summary>A path given on the command line, else the last folder (when Settings > General says so), else home.</summary>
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
        return settings.StartFolder(Binder.Core.Shell.KnownFolders.Home, last => Directory.Exists(last) || Binder.Core.Places.Location.IsVirtual(last));
    }

    private void SaveSettings()
    {
        try { settings.Save(BinderSettings.DefaultFile); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* settings are a convenience */ }
    }
}
