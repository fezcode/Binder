using Binder.Core.Operations;
using Binder.Operations;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using WinRT.Interop;

namespace Binder;

public sealed partial class MainWindow : IOperationsHost
{
    private OperationsController operations = null!;

    private void ConfigureOperations()
    {
        operations = new OperationsController(this);
        ShellFileOperation.OwnerWindow = WindowNative.GetWindowHandle(this); // owner of any stock Windows prompt
    }

    XamlRoot IOperationsHost.XamlRoot => Root.XamlRoot;
    DispatcherQueue IOperationsHost.Dispatcher => DispatcherQueue;
    void IOperationsHost.ShowBanner(string text) => ShowBanner(text);

    void IOperationsHost.ShowProgress(string? text, double fraction)
    {
        ProgressPanel.Visibility = text is null ? Visibility.Collapsed : Visibility.Visible;
        ProgressText.Text = text ?? "";
        ProgressBarControl.Value = Math.Clamp(fraction, 0, 1);
    }

    async Task IOperationsHost.RefreshAndSelectAsync(IReadOnlyList<string> paths)
    {
        await RefreshAsync();
        SelectPaths(paths);
    }

    private void ProgressCancelClick(object sender, RoutedEventArgs e) => operations.CancelRunning();

    /// <summary>Selects the rows for these paths (only those visible in the current list).</summary>
    private void SelectPaths(IReadOnlyList<string> paths)
    {
        if (paths.Count == 0) return;
        var wanted = new HashSet<string>(paths.Select(p => p.TrimEnd('\\')), StringComparer.OrdinalIgnoreCase);
        var matches = rows.Where(r => !r.IsNote && wanted.Contains(r.Entry.Path.TrimEnd('\\'))).ToList();
        if (matches.Count == 0) return;
        FileList.SelectedItems.Clear();
        foreach (var vm in matches) FileList.SelectedItems.Add(vm);
        FileList.ScrollIntoView(matches[0]);
    }
}
