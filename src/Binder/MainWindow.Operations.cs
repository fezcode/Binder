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
        UseDarkWin32Menus();
    }

    /// <summary>
    /// Makes classic Win32 popup menus ("More options") dark like the rest of Binder. Uses the uxtheme
    /// entry points Explorer itself uses (ordinals 135/136, undocumented but stable since Windows 10 1903);
    /// if they are missing the menus simply stay light.
    /// </summary>
    private static void UseDarkWin32Menus()
    {
        try
        {
            nint uxtheme = System.Runtime.InteropServices.NativeLibrary.Load("uxtheme.dll");
            nint setMode = GetProcAddress(uxtheme, 135);
            nint flush = GetProcAddress(uxtheme, 136);
            if (setMode == 0 || flush == 0) return;
            unsafe
            {
                ((delegate* unmanaged<int, int>)setMode)(2); // PreferredAppMode.ForceDark
                ((delegate* unmanaged<void>)flush)();        // FlushMenuThemes
            }
        }
        catch (DllNotFoundException) { }
    }

    [System.Runtime.InteropServices.DllImport("kernel32.dll")] private static extern nint GetProcAddress(nint module, nint ordinal);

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
        ActiveList.SelectedItems.Clear();
        foreach (var vm in matches) ActiveList.SelectedItems.Add(vm);
        ActiveList.ScrollIntoView(matches[0]);
    }
}
