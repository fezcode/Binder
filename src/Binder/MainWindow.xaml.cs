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
        string start = StartFolder();
        NavigateTo(start, select: startSelect);
        ShowTestDialog();
        // Window.Close() (our red button) does not raise AppWindow.Closing, so save on both paths.
        AppWindow.Closing += (_, _) => RememberBounds();
        Closed += (_, _) => serverHold?.Dispose();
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
        if (string.Equals(target, tree.Folder, StringComparison.OrdinalIgnoreCase))
        {
            // It may have waited hours.
            _ = startSelect is { } file ? ((Binder.Operations.IOperationsHost)this).RefreshAndSelectAsync([file]) : RefreshAsync();
            return;
        }
        history = new Binder.Core.Model.NavigationHistory(); // Back must not lead to the folder it was built with
        if (tabs.Count > 0) tabs[0] = new TabState(history);
        NavigateTo(target, select: startSelect);
    }

    private Microsoft.UI.Dispatching.DispatcherQueueTimer? testDialogTimer;

    /// <summary>Test instances only: BINDER_TEST_DIALOG=delete|clash|about|pattern|problems|stall|stallrun|inuse shows that modal at start, so its
    /// look can be checked without sending keys to the desktop.</summary>
    private void ShowTestDialog()
    {
        if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("BINDER_INSTANCE"))) return;
        if (Environment.GetEnvironmentVariable("BINDER_TEST_DIALOG") is not { Length: > 0 } which) return;
        var timer = testDialogTimer = DispatcherQueue.CreateTimer();
        timer.Interval = TimeSpan.FromSeconds(2);
        timer.IsRepeating = false;
        timer.Tick += async (_, _) =>
        {
            try
            {
                switch (which)
                {
                    case "delete": await Binder.Operations.Dialogs.ConfirmPermanentDeleteAsync(Root.XamlRoot, 4, "a"); break;
                    case "clash": await Binder.Operations.Dialogs.AskClashAsync(Root.XamlRoot, new Binder.Core.Operations.Clash(@"C:\Windows\notepad.exe", @"C:\Windows\System32\notepad.exe", false)); break;
                    case "about": await ShowAboutAsync(); break;
                    case "servers": ShowSettings("servers"); break;
                    case "rename":
                        // F2 on the first file, in whatever view the window opened in (the folder's view or BINDER_TEST_VIEW).
                        if (Environment.GetEnvironmentVariable("BINDER_TEST_VIEW") is { Length: > 0 } view) ApplyView(Enum.Parse<Binder.Core.Settings.ViewMode>(view), save: false);
                        await Task.Delay(800);
                        if (rows.FirstOrDefault(r => !r.IsNote && !r.Entry.IsFolder) is { } first) { ActiveList.SelectedItem = first; BeginRenameSelection(); }
                        break;
                    case "remoteedit":
                        // Opens the server file BINDER_TEST_DEST for editing, then "saves" a change to the copy 3 s later.
                        if (Environment.GetEnvironmentVariable("BINDER_TEST_DEST") is { Length: > 0 } editPath
                            && await operations.OpenForEditAsync(editPath) is { } opened)
                        {
                            WatchRemoteEdit(opened);
                            await Task.Delay(3000);
                            await File.AppendAllTextAsync(opened.LocalFile, " edited by Binder test");
                        }
                        break;
                    case "serversoff":
                        // Servers turned off while this window shows a server folder (as Settings > Servers does it).
                        await Task.Delay(6000);
                        settings.ServersEnabled = false;
                        await RemoteGate.TurnOffAsync();
                        App.Current.ServersChanged();
                        break;
                    case "remotecopy":
                        // A real copy of BINDER_TEST_FILE to the server folder BINDER_TEST_DEST (an sftp:// address).
                        if (Environment.GetEnvironmentVariable("BINDER_TEST_FILE") is { Length: > 0 } upload && File.Exists(upload)
                            && Environment.GetEnvironmentVariable("BINDER_TEST_DEST") is { Length: > 0 } server)
                            await operations.CopyOrMoveAsync(Binder.Core.Operations.TransferKind.Copy, [upload], server);
                        break;
                    case "servereditor": await ServerEditor.EditAsync(Root.XamlRoot, settings.Servers.FirstOrDefault()); break;
                    case "pattern": await SelectByPatternAsync(); break;
                    case "problems":
                        await Binder.Operations.Dialogs.ShowProblemAsync(Root.XamlRoot, Binder.Core.Operations.ProblemReport.Build(
                            [.. Enumerable.Range(1, 8).Select(i => new Binder.Core.Operations.OpFailure($@"C:\Work\report {i}.docx", i % 2 == 0 ? "Access is denied." : "It's in use by another program."))],
                            "moved", _ => []), canRetry: false);
                        break;
                    case "stall": await Binder.Operations.Dialogs.StallWarning(Root.XamlRoot, "Deleting", "node_modules", 10).ShowAsync(); break;
                    case "oplist":
                        // A real new folder and rename, then the Operations list: how finished rows read.
                        if (tree.Folder is { } here && await operations.NewItemAsync(here, folderItem: true) is { } made)
                            await operations.RenameAsync(made, "Renamed " + DateTime.Now.Ticks);
                        break;
                    case "stallrun": await operations.RunSilentForTestAsync(TimeSpan.FromSeconds(40)); break;
                    case "opdetails":
                        // A real copy of BINDER_TEST_FILE into BINDER_TEST_DEST, with its details window open while it runs.
                        if (Environment.GetEnvironmentVariable("BINDER_TEST_FILE") is { Length: > 0 } big && File.Exists(big)
                            && Environment.GetEnvironmentVariable("BINDER_TEST_DEST") is { Length: > 0 } dest && Directory.Exists(dest))
                        {
                            var copy = operations.CopyOrMoveAsync(Binder.Core.Operations.TransferKind.Copy, [big], dest);
                            await Task.Delay(1500);
                            // BINDER_TEST_OPEN_DETAILS=0: leave it to the Operations list (opened through UI Automation).
                            if (runningOp is { } op && Environment.GetEnvironmentVariable("BINDER_TEST_OPEN_DETAILS") != "0") OpenOperationDetails(op);
                            await copy;
                        }
                        break;
                    case "inuse":
                        // A real delete of a file this process holds open: the whole path from the shell's error to the modal.
                        if (Environment.GetEnvironmentVariable("BINDER_TEST_FILE") is { Length: > 0 } file && File.Exists(file))
                        {
                            using var held = new FileStream(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
                            await operations.DeleteAsync([file], permanent: false);
                            await Task.Delay(TimeSpan.FromSeconds(30)); // keep holding it while the modal is looked at
                        }
                        break;
                }
            }
            catch (Exception e) { App.Log("test dialog", e); }
        };
        timer.Start();
    }

    /// <summary>The file a start argument named: selected once its folder shows.</summary>
    private string? startSelect;

    /// <summary>A path given on the command line, else the last folder (when Settings > General says so), else home.</summary>
    private string StartFolder()
    {
        startSelect = null;
        if (startArgument is { } arg)
        {
            string trimmed = arg.Trim().Trim('"');
            if (Binder.Core.Places.Location.IsVirtual(trimmed)) return trimmed; // binder:recycle, \\server …
            if (trimmed.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) && File.Exists(trimmed)) return Path.GetFullPath(trimmed);
            if (File.Exists(trimmed)) { startSelect = Path.GetFullPath(trimmed); return Path.GetDirectoryName(startSelect)!; }
            if (Binder.Core.Model.Locations.TryNormalize(trimmed) is { } dir) return dir;
        }
        return settings.StartFolder(Binder.Core.Shell.KnownFolders.Home, last => Directory.Exists(last) || (Binder.Core.Places.Location.IsVirtual(last) && (!Binder.Core.Places.Location.IsRemote(last) || RemoteGate.On)));
    }

    private void SaveSettings()
    {
        try { settings.Save(BinderSettings.DefaultFile); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* settings are a convenience */ }
    }
}
