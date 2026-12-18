using Binder.Core.Places;
using System.Diagnostics;
using Binder.Core.Model;
using Binder.Core.Settings;
using Binder.Core.Shell;
using Binder.Core.Sidebar;
using Binder.Imaging;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Windows.ApplicationModel.DataTransfer;
using Windows.System;

namespace Binder;

public sealed partial class MainWindow
{
    private NavigationHistory history = new(); // the active tab's history
    private readonly IconProvider icons = new();

    /// <summary>Loads the folder into the list (Task 9 fills this in).</summary>
    partial void OnNavigated(string folder);
    partial void OnSortChanged();
    partial void OnShowHiddenChanged();
    /// <summary>The selected item's path, if any (Task 9 fills this in).</summary>
    partial void GetSelectedPath(ref string? path);

    private void ConfigureToolbar()
    {
        foreach (var e in new FrameworkElement[] { NavPill, TitleButton, GoToBox, SortPill, ViewPill, ActionPill, SearchPill })
            AddPassthrough(e);
        SyncToolbarMenus();
    }

    /// <summary>
    /// Shows <paramref name="folder"/>. A folder that no longer exists falls back to its nearest existing parent
    /// once the (off-thread) read reports it missing.
    /// </summary>
    internal void NavigateTo(string folder, bool addToHistory = true, string? select = null)
    {
        selectOnArrival = select; // a file typed in the address bar, or "Show in Folder"
        // Arriving in a folder that contains the one we're leaving (Back, Up, a parent crumb) selects the child we
        // came out of, as Finder does.
        if (tree.Folder is { } leaving && !string.Equals(leaving, folder, StringComparison.OrdinalIgnoreCase)) cameFrom = leaving;
        if (addToHistory) history.Navigate(folder);
        UpdateChrome(folder);
        OnNavigated(folder);
        RenderTabs();
    }

    private void UpdateChrome(string folder)
    {
        BackButton.IsEnabled = history.CanGoBack;
        ForwardButton.IsEnabled = history.CanGoForward;
        bool isRoot = !Location.IsVirtual(folder) && Path.GetPathRoot(folder) is { } root && string.Equals(root, folder, StringComparison.OrdinalIgnoreCase);
        TitleText.Text = isRoot ? DriveTitleFor(folder) : Location.Title(folder);
        // Screen readers read the button's name: keep it in step (it was copied from the first title only).
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(TitleButton, TitleText.Text);
        Title = TitleText.Text + " — Binder";
        HighlightSidebar();
        TitleIcon.Source = null;
        if (!Location.IsVirtual(folder)) _ = SetTitleIcon(folder);
    }

    private async Task SetTitleIcon(string folder)
    {
        try
        {
            // Inside an archive the folder doesn't exist on disk: show the archive's own icon.
            var zip = Location.SplitZip(folder);
            var icon = zip is { } z ? await icons.GetAsync(z.ZipFile, false, 20) : await icons.GetAsync(folder, true, 20); // resumes on the UI thread
            if (history.Current == folder) TitleIcon.Source = IconImages.ToImageSource(icon);
        }
        catch (Exception e) when (e is System.Runtime.InteropServices.COMException or IOException or UnauthorizedAccessException or ArgumentException) { }
    }

    private void GoBack() { if (history.CanGoBack) NavigateTo(history.GoBack(), addToHistory: false); }
    private void GoForward() { if (history.CanGoForward) NavigateTo(history.GoForward(), addToHistory: false); }
    private void BackClick(object sender, RoutedEventArgs e) => GoBack();
    private void ForwardClick(object sender, RoutedEventArgs e) => GoForward();

    // ---- Go to folder ------------------------------------------------------------------------------

    private void TitleClick(object sender, RoutedEventArgs e) => BeginGoTo();

    private void GoToAccelerator(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs e)
    {
        e.Handled = true;
        BeginGoTo();
    }

    private void BeginGoTo()
    {
        TitleButton.Visibility = Visibility.Collapsed;
        GoToBox.Visibility = Visibility.Visible;
        GoToBox.Text = history.Current ?? "";
        GoToBox.ClearValue(Control.ForegroundProperty);
        GoToBox.SelectAll();
        GoToBox.Focus(FocusState.Keyboard);
    }

    private void EndGoTo()
    {
        GoToBox.Visibility = Visibility.Collapsed;
        TitleButton.Visibility = Visibility.Visible;
    }

    private void GoToKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Escape)
        {
            EndGoTo();
            e.Handled = true;
        }
        else if (e.Key == VirtualKey.Enter)
        {
            e.Handled = true;
            if (Binder.Core.Remote.RemoteLocation.Parse(GoToBox.Text.Trim()) is { } server)
            {
                EndGoTo();
                NavigateTo(server.Format()); // a server address; reading it says so if Servers are off
            }
            else if (Locations.TryLocate(GoToBox.Text) is { } target)
            {
                EndGoTo();
                NavigateTo(target.Folder, select: target.Select); // a file's path opens its folder with the file selected
            }
            else
            {
                RejectGoTo();
            }
        }
    }

    private void GoToLostFocus(object sender, RoutedEventArgs e) => EndGoTo();

    private void GoToTextChanged(object sender, TextChangedEventArgs e) => GoToBox.ClearValue(Control.ForegroundProperty);

    /// <summary>Not an existing folder: tint the text red and shake the box.</summary>
    private void RejectGoTo()
    {
        GoToBox.Foreground = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 0xFF, 0x6B, 0x63));
        var shake = new DoubleAnimationUsingKeyFrames { Duration = TimeSpan.FromMilliseconds(320) };
        double[] xs = [0, -10, 9, -7, 5, -3, 0];
        for (int i = 0; i < xs.Length; i++)
            shake.KeyFrames.Add(new LinearDoubleKeyFrame { Value = xs[i], KeyTime = TimeSpan.FromMilliseconds(i * 320.0 / (xs.Length - 1)) });
        Storyboard.SetTarget(shake, GoToShake);
        Storyboard.SetTargetProperty(shake, "X");
        var board = new Storyboard();
        board.Children.Add(shake);
        board.Begin();
    }

    // ---- Menus -------------------------------------------------------------------------------------

    private void SyncToolbarMenus()
    {
        var s = currentSort;
        SortName.IsChecked = s.Column == SortColumn.Name;
        SortModified.IsChecked = s.Column == SortColumn.Modified;
        SortCreated.IsChecked = s.Column == SortColumn.Created;
        SortAccessed.IsChecked = s.Column == SortColumn.Accessed;
        SortExtension.IsChecked = s.Column == SortColumn.Extension;
        SortSize.IsChecked = s.Column == SortColumn.Size;
        SortKind.IsChecked = s.Column == SortColumn.Kind;
        SortAscending.IsChecked = s.Ascending;
        SortDescending.IsChecked = !s.Ascending;
        ShowHiddenItem.IsChecked = settings.ShowHidden;
        ButtonsLeftItem.IsChecked = settings.WindowButtons == WindowButtonsPosition.Left;
        ButtonsRightItem.IsChecked = settings.WindowButtons == WindowButtonsPosition.Right;
        ButtonsWindowsItem.IsChecked = settings.WindowButtons == WindowButtonsPosition.Windows;
        SyncViewOptionMenus();
        MenubarChanged();
    }

    internal void ApplySort(SortSpec spec)
    {
        currentSort = spec;
        RememberCurrentView(v => v with { Sort = spec });
        SyncToolbarMenus();
        OnSortChanged();
    }

    private void SortColumnClick(object sender, RoutedEventArgs e)
    {
        var column = Enum.Parse<SortColumn>((string)((FrameworkElement)sender).Tag);
        ApplySort(currentSort with { Column = column });
    }

    private void SortDirectionClick(object sender, RoutedEventArgs e) =>
        ApplySort(currentSort with { Ascending = ReferenceEquals(sender, SortAscending) });

    internal void SetShowHidden(bool show)
    {
        settings.ShowHidden = show;
        SaveSettings();
        SyncToolbarMenus();
        OnShowHiddenChanged();
    }

    private void ShowHiddenClick(object sender, RoutedEventArgs e) => SetShowHidden(ShowHiddenItem.IsChecked);

    private void WindowButtonsLeftClick(object sender, RoutedEventArgs e) => ApplyWindowButtonsPosition(WindowButtonsPosition.Left);
    private void WindowButtonsRightClick(object sender, RoutedEventArgs e) => ApplyWindowButtonsPosition(WindowButtonsPosition.Right);
    private void WindowButtonsWindowsClick(object sender, RoutedEventArgs e) => ApplyWindowButtonsPosition(WindowButtonsPosition.Windows);

    private void CopyPathClick(object sender, RoutedEventArgs e)
    {
        string? path = null;
        GetSelectedPath(ref path);
        path ??= history.Current;
        if (path is null) return;
        var data = new DataPackage();
        data.SetText(path);
        Clipboard.SetContent(data);
    }

    private void OpenTerminalClick(object sender, RoutedEventArgs e)
    {
        if (history.Current is { } folder) OpenTerminalAt(folder);
    }

    /// <summary>Starts the terminal chosen in Settings in <paramref name="folder"/>; says so when it can't.</summary>
    private void OpenTerminalAt(string folder)
    {
        if (Location.IsRemote(folder)) { ShowBanner("Open a terminal on a server with ssh; Binder's terminals open local folders."); return; }
        var choice = settings.Terminal;
        if (!Binder.Core.Shell.Terminal.TryCommand(choice, settings.TerminalCommand, folder, out var psi, out var error))
        {
            // Windows Terminal isn't installed: Windows PowerShell is always there.
            if (choice == Binder.Core.Shell.TerminalChoice.WindowsTerminal
                && Binder.Core.Shell.Terminal.TryCommand(Binder.Core.Shell.TerminalChoice.WindowsPowerShell, null, folder, out psi, out _)) { }
            else { ShowBanner($"Couldn't open {Binder.Core.Shell.Terminal.Title(choice)}: {error}"); return; }
        }
        try { Process.Start(psi!)?.Dispose(); }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            ShowBanner($"Couldn't open {Binder.Core.Shell.Terminal.Title(choice)}: {e.Message}");
        }
    }
}
