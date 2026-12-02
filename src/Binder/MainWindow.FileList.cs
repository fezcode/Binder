using System.Runtime.InteropServices;
using System.Collections.ObjectModel;
using System.Globalization;
using Binder.Core.Formatting;
using Binder.Core.Model;
using Binder.Core.Shell;
using Binder.Core.Watching;
using Binder.Imaging;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;

namespace Binder;

public sealed partial class MainWindow
{
    private readonly FolderReader reader = new(new KindProvider());
    private readonly ExpandableTree tree = new();
    private readonly LatestOnly loads = new();
    private readonly FolderWatcher watcher = new(TimeSpan.FromMilliseconds(150));
    private ObservableCollection<RowVm> rows = [];
    private ColumnLayout columns = null!;
    private long? freeBytes;
    private TextBlock? measurer;
    private readonly Dictionary<string, double> measured = new(StringComparer.Ordinal);
    private DispatcherTimer? bannerTimer;

    // Space in the Name column taken by everything except the text: padding, chevron, icon and gaps.
    private const double NameChrome = 4 + 20 + 4 + 16 + 6 + 8;

    private void ConfigureFileList()
    {
        columns = (ColumnLayout)Root.Resources["Columns"];
        for (int i = 0; i < 3; i++) columns.Set(i, settings.ColumnWidths[i]);
        HookSplitter(SplitName, 0);
        HookSplitter(SplitDate, 1);
        HookSplitter(SplitSize, 2);
        ApplyAccent(settings.Accent);
        tree.Sort(settings.Sort);
        UpdateHeaderChevrons();
        FileList.ItemsSource = rows;
        watcher.Changed += () => DispatcherQueue.TryEnqueue(() => _ = RefreshAsync());
        Closed += (_, _) => watcher.Dispose();
    }

    private void ApplyAccent(string hex)
    {
        if (hex.Length != 7 || hex[0] != '#' || !uint.TryParse(hex[1..], NumberStyles.HexNumber, null, out uint rgb)) return;
        var color = Windows.UI.Color.FromArgb(255, (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
        ((SolidColorBrush)Application.Current.Resources["AccentBrush"]).Color = color; // the selected row pill
    }

    private void HookSplitter(Controls.Splitter splitter, int column)
    {
        double start = 0;
        splitter.DragStarted += () => start = columns[column];
        splitter.Dragged += dx =>
        {
            columns.Set(column, start + dx);
            if (column == 0) RefitNames();
        };
        splitter.DragCompleted += () =>
        {
            settings.ColumnWidths = [columns[0], columns[1], columns[2], settings.ColumnWidths[3]];
            SaveSettings();
        };
    }

    // ---- Loading -----------------------------------------------------------------------------------

    partial void OnNavigated(string folder) => _ = LoadFolderAsync(folder);


    private async Task LoadFolderAsync(string folder)
    {
        var token = loads.Begin();
        ReadResult result;
        try { result = await reader.ReadAsync(folder, settings.ShowHidden, token); }
        catch (OperationCanceledException) { return; }
        if (!loads.IsCurrent(token)) return;

        if (result.Status == ReadStatus.NotFound)
        {
            string nearest = await Task.Run(() => Locations.NearestExisting(folder));
            if (loads.IsCurrent(token)) NavigateTo(nearest);
            return;
        }
        ShowFolderMessage(result);

        deepWalk?.Cancel();
        tree.SetRoot(folder, result.Entries);
        SyncRows(forceReset: true);
        if (rows.Count > 0) FileList.ScrollIntoView(rows[0]);
        freeBytes = await Task.Run(() => FreeSpace(folder));
        if (!loads.IsCurrent(token)) return;
        UpdateStatus();
        UpdatePathBar();
        WatchVisibleFolders();
        settings.LastFolder = folder;
        // After layout, so the list's rows exist and focus does not land on the first sidebar button.
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () => FileList.Focus(FocusState.Programmatic));
    }

    /// <summary>Centered message for a folder that could not be listed (denied, or an I/O error with its reason).</summary>
    private void ShowFolderMessage(ReadResult result)
    {
        ListMessage.Text = result.Status switch
        {
            ReadStatus.AccessDenied => "You don't have permission to see this folder.",
            ReadStatus.Error => $"Couldn't read this folder: {result.Message}",
            _ => "",
        };
        ListMessage.Visibility = ListMessage.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private static long? FreeSpace(string folder)
    {
        try { return Path.GetPathRoot(folder) is { } root ? new DriveInfo(root).AvailableFreeSpace : null; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { return null; }
    }

    private void WatchVisibleFolders()
    {
        if (tree.Folder is { } folder) watcher.Watch(tree.ExpandedPaths.Prepend(folder).ToList());
    }

    /// <summary>Re-reads the folder and every expanded sub-folder after a change on disk (or F5).</summary>
    private async Task RefreshAsync()
    {
        if (tree.Folder is not { } folder) return;
        var expanded = tree.ExpandedPaths.ToList();
        bool hidden = settings.ShowHidden;
        var rootTask = reader.ReadAsync(folder, hidden, default);
        var childTasks = expanded.Select(p => (p, reader.ReadAsync(p, hidden, default))).ToList();
        var root = await rootTask;
        var children = new List<(string Path, ReadResult Result)>();
        foreach (var (p, t) in childTasks) children.Add((p, await t));
        if (!string.Equals(tree.Folder, folder, StringComparison.OrdinalIgnoreCase)) return; // navigated meanwhile

        if (root.Status == ReadStatus.NotFound)
        {
            string nearest = await Task.Run(() => Locations.NearestExisting(folder));
            if (string.Equals(tree.Folder, folder, StringComparison.OrdinalIgnoreCase)) NavigateTo(nearest);
            return;
        }
        ShowFolderMessage(root);
        using (tree.Batch())
        {
            tree.SetRoot(folder, root.Entries);
            foreach (var (p, r) in children)
                if (tree.IsExpanded(p)) tree.SetChildren(p, r);
        }
        SyncRows();
        freeBytes = await Task.Run(() => FreeSpace(folder));
        UpdateStatus();
        UpdatePathBar();
        WatchVisibleFolders();
    }

    partial void OnShowHiddenChanged() => _ = RefreshAsync();

    partial void OnSortChanged()
    {
        tree.Sort(settings.Sort);
        SyncRows();
        UpdateHeaderChevrons();
    }

    partial void GetSelectedPath(ref string? path)
    {
        if (FileList.SelectedItem is RowVm { IsNote: false } vm) path = vm.Entry.Path;
    }

    // ---- Rows --------------------------------------------------------------------------------------

    /// <summary>Brings the list in line with the tree: in-place edits when possible, otherwise a rebuild.</summary>
    private void SyncRows(bool forceReset = false)
    {
        var next = tree.Rows;
        var plan = forceReset
            ? new RowDiff.Plan(true, [], [])
            : RowDiff.Compute(rows.Select(r => r.Key).ToList(), next.Select(r => r.Key).ToList());

        if (plan.Reset)
        {
            var selected = forceReset ? [] : FileList.SelectedItems.OfType<RowVm>().Select(r => r.Key).ToHashSet();
            rows = new ObservableCollection<RowVm>(next.Select(r => new RowVm(r)));
            FileList.ItemsSource = rows;
            foreach (var vm in rows.Where(r => selected.Contains(r.Key))) FileList.SelectedItems.Add(vm);
        }
        else
        {
            foreach (int i in plan.RemoveAt) rows.RemoveAt(i);
            foreach (int i in plan.InsertAt) rows.Insert(i, new RowVm(next[i]));
            for (int i = 0; i < next.Count; i++) rows[i].Update(next[i]);
        }
        RepaintBands();
        if (cutPaths.Count > 0)
            foreach (var vm in rows) vm.IsCut = !vm.IsNote && cutPaths.Contains(vm.Entry.Path);
        UpdateStatus();
    }

    /// <summary>Alternating bands follow row position, which shifts when rows are inserted or removed.</summary>
    private void RepaintBands()
    {
        for (int i = 0; i < rows.Count; i++) rows[i].IsBand = i % 2 == 1;
    }

    private void RowPointerEntered(object sender, PointerRoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is RowVm vm) vm.IsHovered = true;
    }

    private void RowPointerExited(object sender, PointerRoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is RowVm vm) vm.IsHovered = false;
    }

    private void FileListContainerContentChanging(ListViewBase sender, ContainerContentChangingEventArgs args)
    {
        if (args.InRecycleQueue)
        {
            if (args.Item is RowVm gone) gone.IsHovered = false;
            return;
        }
        if (args.Item is not RowVm vm) return;
        vm.IsBand = args.ItemIndex % 2 == 1;
        vm.FitName(NameTextWidth(vm), Measure);
        if (!vm.IconRequested && !vm.IsNote) LoadIcon(vm);
    }

    private void LoadIcon(RowVm vm)
    {
        vm.IconRequested = true;
        var entry = vm.Entry;
        _ = Apply();

        async Task Apply()
        {
            try
            {
                var icon = await icons.GetAsync(entry.Path, entry.IsFolder, 16); // resumes on the UI thread
                vm.Icon = IconImages.ToImageSource(icon);
            }
            catch (Exception e) when (e is COMException or IOException or UnauthorizedAccessException or ArgumentException) { }
        }
    }

    private double NameTextWidth(RowVm vm) => Math.Max(20, columns.Name - NameChrome - vm.Row.Depth * 20);

    private void RefitNames()
    {
        foreach (var vm in rows)
            if (FileList.ContainerFromItem(vm) is not null) vm.FitName(NameTextWidth(vm), Measure);
    }

    /// <summary>Width of <paramref name="text"/> in the row font, cached.</summary>
    private double Measure(string text)
    {
        if (measured.TryGetValue(text, out double w)) return w;
        measurer ??= new TextBlock { FontSize = 13, FontFamily = (FontFamily)Application.Current.Resources["UiFont"] };
        measurer.Text = text;
        measurer.Measure(new Windows.Foundation.Size(double.PositiveInfinity, double.PositiveInfinity));
        w = measurer.DesiredSize.Width;
        if (measured.Count > 20_000) measured.Clear();
        measured[text] = w;
        return w;
    }

    // ---- Expand / open -----------------------------------------------------------------------------

    private void ChevronTapped(object sender, TappedRoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is not RowVm { IsNote: false } vm || !vm.Entry.IsFolder) return;
        e.Handled = true;
        bool deep = (Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(Windows.System.VirtualKey.Menu)
                     & Windows.UI.Core.CoreVirtualKeyStates.Down) != 0;
        ToggleExpand(vm.Entry.Path, deep ? 3 : 1);
    }

    // A quick second click on the chevron arrives as DoubleTapped, not Tapped. Treat it as a second toggle and
    // keep it from bubbling to the list, which would otherwise open (navigate into) the folder.
    private void ChevronDoubleTapped(object sender, DoubleTappedRoutedEventArgs e)
    {
        e.Handled = true;
        if (((FrameworkElement)sender).DataContext is RowVm { IsNote: false, Entry.IsFolder: true } vm) ToggleExpand(vm.Entry.Path, 1);
    }

    private void ToggleExpand(string path, int levels)
    {
        if (tree.IsExpanded(path)) Collapse(path);
        else _ = ExpandAsync(path, levels);
    }

    private void Collapse(string path)
    {
        deepWalk?.Cancel();
        tree.Collapse(path);
        SyncRows();
        WatchVisibleFolders();
    }

    private CancellationTokenSource? deepWalk;
    private const int DeepExpandFolderCap = 200;

    /// <summary>
    /// Expands a folder in place. With <paramref name="levels"/> &gt; 1 (Alt+click) it also expands sub-folders,
    /// up to <see cref="DeepExpandFolderCap"/> folders, reading everything first and applying it in one batch.
    /// Navigating away or collapsing cancels the walk.
    /// </summary>
    private async Task ExpandAsync(string path, int levels)
    {
        string? folder = tree.Folder;
        deepWalk?.Cancel();
        var walk = deepWalk = new CancellationTokenSource();
        tree.Expand(path);
        SyncRows();

        var results = new List<(string Path, ReadResult Result)>();
        var frontier = new List<string> { path };
        try
        {
            for (int level = 0; level < levels && frontier.Count > 0 && results.Count < DeepExpandFolderCap; level++)
            {
                var next = new List<string>();
                foreach (var dir in frontier)
                {
                    if (results.Count >= DeepExpandFolderCap) break;
                    var r = await reader.ReadAsync(dir, settings.ShowHidden, walk.Token);
                    results.Add((dir, r));
                    next.AddRange(r.Entries.Where(e => e.IsFolder).Select(e => e.Path));
                }
                frontier = next;
            }
        }
        catch (OperationCanceledException) { return; }

        if (walk.IsCancellationRequested || !string.Equals(tree.Folder, folder, StringComparison.OrdinalIgnoreCase) || !tree.IsExpanded(path)) return;
        using (tree.Batch())
        {
            foreach (var (dir, r) in results)
            {
                tree.Expand(dir);
                tree.SetChildren(dir, r);
            }
        }
        SyncRows();
        WatchVisibleFolders();
    }

    private void FileListDoubleTapped(object sender, DoubleTappedRoutedEventArgs e)
    {
        CancelSlowClick();
        if ((e.OriginalSource as FrameworkElement)?.DataContext is RowVm { IsRenaming: false } vm) Open(vm);
    }

    private void Open(RowVm vm)
    {
        if (vm.IsNote) return;
        if (vm.Entry.IsFolder)
        {
            NavigateTo(vm.Entry.Path);
            return;
        }
        if (Launcher.Open(vm.Entry.Path) is { } error) ShowBanner(error);
    }

    private void ShowBanner(string text)
    {
        BannerText.Text = text;
        Banner.Visibility = Visibility.Visible;
        bannerTimer ??= new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
        bannerTimer.Tick -= HideBanner;
        bannerTimer.Tick += HideBanner;
        bannerTimer.Start();
    }

    private void HideBanner(object? sender, object e)
    {
        bannerTimer?.Stop();
        Banner.Visibility = Visibility.Collapsed;
    }

    // ---- Selection, header, status -----------------------------------------------------------------

    private void FileListSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        foreach (var vm in e.RemovedItems.OfType<RowVm>()) vm.IsSelected = false;
        foreach (var vm in e.AddedItems.OfType<RowVm>()) vm.IsSelected = true;
        UpdateStatus();
        UpdatePathBar();
    }

    private void UpdateStatus()
    {
        int total = rows.Count(r => !r.IsNote);
        int selected = FileList.SelectedItems.OfType<RowVm>().Count(r => !r.IsNote);
        StatusLine.Text = StatusText.Build(selected, total, freeBytes, CultureInfo.CurrentCulture);
    }

    private void HeaderClick(object sender, RoutedEventArgs e)
    {
        var column = Enum.Parse<SortColumn>((string)((FrameworkElement)sender).Tag);
        var s = settings.Sort;
        ApplySort(s.Column == column ? s with { Ascending = !s.Ascending } : new SortSpec(column, true));
    }

    private void UpdateHeaderChevrons()
    {
        var s = settings.Sort;
        string glyph = s.Ascending ? "" : "";
        ChevronName.Glyph = s.Column == SortColumn.Name ? glyph : "";
        ChevronDate.Glyph = s.Column == SortColumn.Modified ? glyph : "";
        ChevronSize.Glyph = s.Column == SortColumn.Size ? glyph : "";
        ChevronKind.Glyph = s.Column == SortColumn.Kind ? glyph : "";
    }
}
