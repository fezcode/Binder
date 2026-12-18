using System.Runtime.InteropServices;
using System.Collections.ObjectModel;
using System.Globalization;
using Binder.Core.Formatting;
using Binder.Core.Model;
using Binder.Core.Places;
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
    private LocationReader? places;
    /// <summary>Reads any location: real folders, ZIP archives, and the virtual places.</summary>
    private LocationReader Places => places ??= new LocationReader(reader) { Remote = RemoteGate.ReadAsync };
    /// <summary>Keeps the connection to the server this window shows open.</summary>
    private IDisposable? serverHold;
    /// <summary>Items of the shown folder left out because their names aren't safe (server folders): said in the status bar.</summary>
    private IReadOnlyList<string> unsafeHere = [];
    private bool searching;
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
        for (int i = 0; i < settings.ColumnWidths.Length; i++) columns.Set(i, settings.ColumnWidths[i]);
        columns.SetShown(settings.ListColumns);
        RowVm.ShowExtensions = settings.ShowExtensions;
        HookSplitter(SplitName, 0);
        BuildOptionalHeaders();
        // Wider-than-window columns scroll sideways; the header follows the list and is clipped to it.
        ListHost.SizeChanged += (_, e) => columns.SetViewport(Math.Max(0, e.NewSize.Width - 28)); // row margins 8 + 20
        ListHeaderClip.SizeChanged += (_, e) => ListHeaderClip.Clip = new RectangleGeometry { Rect = new Windows.Foundation.Rect(0, 0, e.NewSize.Width, e.NewSize.Height) };
        FileList.Loaded += (_, _) =>
        {
            if (FindChild<ScrollViewer>(FileList) is { } scroller)
                scroller.ViewChanging += (_, e) => HeaderShift.X = -e.NextView.HorizontalOffset;
        };
        ApplyAccent(settings.Accent);
        currentView = settings.View; currentSort = settings.Sort; currentGroup = settings.GroupBy; // defaults until a folder is shown
        tree.Sort(currentSort);
        UpdateHeaderChevrons();
        FileList.ItemsSource = rows;
        watcher.Changed += () => DispatcherQueue.TryEnqueue(() => { ForgetFolderSizes(); RefreshForChange(); });
        Closed += (_, _) => watcher.Dispose();
    }

    private void ApplyAccent(string hex)
    {
        if (hex.Length != 7 || hex[0] != '#' || !uint.TryParse(hex[1..], NumberStyles.HexNumber, null, out uint rgb)) return;
        var color = Windows.UI.Color.FromArgb(255, (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
        ((SolidColorBrush)Application.Current.Resources["AccentBrush"]).Color = color; // the selected row pill
        ((SolidColorBrush)Application.Current.Resources["MarqueeFill"]).Color = color; // the selection box
        if (!HighContrast)
        {
            uint text = uint.Parse(Binder.Core.Settings.ThemePalette.TextOn(hex)[1..], NumberStyles.HexNumber);
            ((SolidColorBrush)Application.Current.Resources["SelectedText"]).Color = Windows.UI.Color.FromArgb(255, (byte)(text >> 16), (byte)(text >> 8), (byte)text);
        }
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
            settings.ColumnWidths = columns.ToArray();
            SaveSettings();
        };
        splitter.DoubleClicked += () => FitColumn(column);
    }

    /// <summary>
    /// Double-click on a divider: the column becomes as wide as its widest cell (every row, not only those on
    /// screen) or its title, as in Finder and Explorer.
    /// </summary>
    private void FitColumn(int column)
    {
        const double cellPadding = 24, headerExtra = 34; // the cells' 12 px each side; the title's margin and sort arrow
        double widest;
        if (column == 0)
        {
            // Indent, chevron, icon and the spacing between them, then the name (in full, not middle-truncated).
            widest = Measure("Name") + headerExtra;
            foreach (var vm in rows)
                widest = Math.Max(widest, vm.Indent.Left + 4 + 20 + 4 + 18 + 4 + Measure(vm.IsNote ? vm.DisplayName : vm.ShortName) + (vm.TagBrushes.Count > 0 ? 10 + 6 * vm.TagBrushes.Count : 0) + 16);
        }
        else
        {
            var c = (ListColumn)(column - 1);
            widest = Measure(ListColumns.Title(c)) + headerExtra;
            if (c == ListColumn.Tags) widest = Math.Max(widest, 90);
            else
                foreach (var vm in rows)
                    if (CellText(vm, c) is { Length: > 0 } text) widest = Math.Max(widest, Measure(text) + cellPadding + (c == ListColumn.Size ? 4 : 0));
        }
        columns.Set(column, Math.Ceiling(widest));
        if (column == 0) RefitNames();
        settings.ColumnWidths = columns.ToArray();
        SaveSettings();
    }

    private static string? CellText(RowVm vm, ListColumn c) => c switch
    {
        ListColumn.Modified => vm.DateText,
        ListColumn.Created => vm.CreatedText,
        ListColumn.Size => vm.SizeText,
        ListColumn.Kind => vm.KindText,
        ListColumn.Dimensions => vm.DimensionsText,
        ListColumn.Duration => vm.DurationText,
        ListColumn.Authors => vm.AuthorsText,
        ListColumn.Accessed => vm.AccessedText,
        ListColumn.Extension => vm.ExtensionText,
        ListColumn.Where => vm.WhereText,
        ListColumn.Attributes => vm.AttributesText,
        ListColumn.Comments => vm.CommentText,
        ListColumn.Owner => vm.OwnerText,
        _ => null,
    };

    private static T? FindChild<T>(DependencyObject parent) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is T found) return found;
            if (FindChild<T>(child) is { } deeper) return deeper;
        }
        return null;
    }

    private readonly Dictionary<SortColumn, FontIcon> sortChevrons = [];

    /// <summary>Header button, divider and resize grip for every optional column (hidden ones collapse).</summary>
    private void BuildOptionalHeaders()
    {
        sortChevrons[SortColumn.Name] = ChevronName;
        foreach (var c in ListColumns.All)
        {
            int col = 1 + (int)c;
            var visibility = new Microsoft.UI.Xaml.Data.Binding { Path = new PropertyPath(c + "Visibility"), Source = columns };
            var chevron = new FontIcon
            {
                FontSize = 10, HorizontalAlignment = HorizontalAlignment.Right,
                Foreground = (Brush)Application.Current.Resources["HeaderText"],
                FontFamily = (FontFamily)Application.Current.Resources["IconFont"],
            };
            var label = new Grid();
            label.Children.Add(new TextBlock
            {
                Text = ListColumns.Title(c), FontSize = 13, VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 0, 14, 0),
                FontFamily = (FontFamily)Application.Current.Resources["UiFontSemiBold"],
                Foreground = (Brush)Application.Current.Resources["HeaderText"],
            });
            label.Children.Add(chevron);
            var button = new Button
            {
                Content = label, Style = (Style)Application.Current.Resources["GhostButton"],
                HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch,
                CornerRadius = new CornerRadius(4), Padding = new Thickness(12, 0, 12, 0),
            };
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(button, ListColumns.Title(c));
            if (ListColumns.SortsBy(c) is { } sortBy)
            {
                sortChevrons[sortBy] = chevron;
                button.Click += (_, _) => SortByHeader(sortBy);
            }
            var divider = new Microsoft.UI.Xaml.Shapes.Rectangle
            {
                Width = 1, Height = 16, HorizontalAlignment = HorizontalAlignment.Right, IsHitTestVisible = false,
                Fill = (Brush)Application.Current.Resources["Divider"],
            };
            var grip = new Controls.Splitter { HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 0, -3, 0) };
            HookSplitter(grip, col);
            foreach (FrameworkElement e in new FrameworkElement[] { button, divider, grip })
            {
                Grid.SetColumn(e, col);
                e.SetBinding(UIElement.VisibilityProperty, visibility);
                ListHeaderHost.Children.Add(e);
            }
        }
    }

    /// <summary>Right-click on the List header: choose which columns are shown.</summary>
    private void HeaderRightTapped(object sender, RightTappedRoutedEventArgs e)
    {
        e.Handled = true;
        var menu = new MenuFlyout();
        menu.Items.Add(new ToggleMenuFlyoutItem { Text = "Name", IsChecked = true, IsEnabled = false });
        foreach (var c in ListColumns.All)
        {
            var item = new ToggleMenuFlyoutItem { Text = ListColumns.Title(c), IsChecked = settings.ListColumns.Contains(c) };
            item.Click += (_, _) => SetListColumns(ListColumns.Toggle(settings.ListColumns, c));
            menu.Items.Add(item);
        }
        menu.ShowAt(ListHeaderHost, e.GetPosition(ListHeaderHost));
    }

    internal void SetListColumns(IReadOnlyList<ListColumn> shown)
    {
        settings.ListColumns = [.. shown];
        SaveSettings();
        columns.SetShown(shown);
        if (columns.NeedsMedia) foreach (var vm in rows) if (FileList.ContainerFromItem(vm) is not null) LoadMedia(vm);
        if (columns.NeedsOwner) foreach (var vm in rows) if (FileList.ContainerFromItem(vm) is not null) LoadOwner(vm);
        if (shown.Contains(ListColumn.Tags))
            foreach (var vm in rows) if (FileList.ContainerFromItem(vm) is not null) LoadTags(vm);
    }

    // ---- Loading -----------------------------------------------------------------------------------

    partial void OnNavigated(string folder) => _ = LoadFolderAsync(folder);


    /// <summary>The folder shown before the current navigation (see <see cref="NavigateTo"/>).</summary>
    private string? cameFrom;

    /// <summary>The item to select once the folder being opened has loaded (see <see cref="NavigateTo"/>).</summary>
    private string? selectOnArrival;

    private async Task LoadFolderAsync(string folder)
    {
        var token = loads.Begin();
        loadingFolder = folder; // view, sort and grouping changes made while it loads belong to it
        var kind = Location.KindOf(folder);
        var lastHold = serverHold;
        serverHold = kind == LocationKind.Remote && RemoteGate.On && Binder.Core.Remote.RemoteLocation.Parse(folder) is { } server ? RemoteGate.Hold(server) : null;
        lastHold?.Dispose();
        ReadResult result;
        try { result = await Places.ReadAsync(folder, settings.ShowHidden, token); }
        catch (OperationCanceledException) { return; }
        if (!loads.IsCurrent(token)) return;

        if (result.Status == ReadStatus.NotFound && kind is LocationKind.Folder or LocationKind.Zip)
        {
            string nearest = await Task.Run(() => Locations.NearestExisting(folder));
            if (loads.IsCurrent(token)) NavigateTo(nearest);
            return;
        }
        ShowFolderMessage(result);
        unsafeHere = result.Unsafe;
        if (kind == LocationKind.Recents && result.Entries.Count == 0)
        {
            ListMessage.Text = "No recent files. Windows may have recent items turned off (Settings › Personalization › Start).";
            ListMessage.Visibility = Visibility.Visible;
        }

        deepWalk?.Cancel();
        RestartFolderSizes(); // totals for the folder we left aren't needed any more
        using (tree.Batch()) // the folder's view and its entries in one sort and rebuild, not one per change
        {
            TakeFolderView(folder);
            tree.SetRoot(folder, result.Entries);
        }
        loadingFolder = null; // shown now: changes apply to it as usual
        SyncRows(forceReset: true);
        if (ArrivalView(folder) is var wanted && wanted != currentView) ApplyView(wanted, save: false);
        ShowDrivesPage(kind == LocationKind.ThisPc);
        string? backTo = selectOnArrival ?? Locations.ChildToward(folder, cameFrom);
        cameFrom = null;
        selectOnArrival = null;
        if (backTo is not null && rows.FirstOrDefault(r => !r.IsNote && string.Equals(r.Entry.Path, backTo, StringComparison.OrdinalIgnoreCase)) is { } child)
        {
            ActiveList.SelectedItem = child;
            ActiveList.ScrollIntoView(child, ScrollIntoViewAlignment.Default);
        }
        else if (rows.Count > 0) ActiveList.ScrollIntoView(rows[0]);
        SchedulePreviewPane();
        freeBytes = kind is LocationKind.Folder or LocationKind.Zip ? await Task.Run(() => FreeSpace(folder)) : null;
        if (!loads.IsCurrent(token)) return;
        UpdateStatus();
        UpdatePathBar();
        WatchVisibleFolders();
        if (kind != LocationKind.Search) settings.NoteFolder(folder);
        if (kind == LocationKind.Search) _ = RunSearchAsync(folder, token);
        OnViewNavigated();
        // After layout, so the list's rows exist and focus does not land on the first sidebar button.
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () => { if (drivesShown) driveFirstOpen?.Focus(FocusState.Programmatic); else ActiveList.Focus(FocusState.Programmatic); });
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

    /// <summary>Streams search hits into the list as they arrive; stops when the user navigates away.</summary>
    private async Task RunSearchAsync(string location, CancellationToken token)
    {
        if (Location.ParseSearch(location) is not { } search) return;
        var hits = new List<FileEntry>();
        searching = true;
        UpdateStatus();
        try
        {
            // A server folder is searched by walking it over SFTP (names, kind/date/size filters; not contents).
            var batches = Binder.Core.Remote.RemoteLocation.Parse(search.Folder) is { } server
                ? RemoteGate.SearchAsync(server, SearchQuery.Parse(search.Query, DateTime.Now), settings.ShowHidden, token)
                : FileSearch.RunAsync(search.Folder, search.Query, settings.ShowHidden, token);
            await foreach (var batch in batches)
            {
                if (!loads.IsCurrent(token)) return;
                hits.AddRange(batch.Hits);
                tree.SetRoot(location, hits.ToList());
                SyncRows();
            }
        }
        catch (OperationCanceledException) { return; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or Binder.Core.Remote.RemoteException) { ShowBanner($"Search stopped: {e.Message}"); }
        finally
        {
            if (loads.IsCurrent(token))
            {
                searching = false;
                ListMessage.Text = hits.Count == 0 ? $"No items named like “{search.Query}”." : "";
                ListMessage.Visibility = hits.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
                UpdateStatus();
            }
        }
    }

    private void WatchVisibleFolders()
    {
        if (tree.Folder is not { } folder) return;
        switch (Location.KindOf(folder))
        {
            case LocationKind.Folder:
                watcher.Watch(tree.ExpandedPaths.Prepend(folder).ToList());
                break;
            case LocationKind.Recycle:
                // The bin's record folders change whenever anything is recycled, restored or emptied.
                string sid = System.Security.Principal.WindowsIdentity.GetCurrent().User!.Value;
                watcher.Watch(DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed && d.IsReady)
                    .Select(d => Path.Combine(d.Name, "$Recycle.Bin", sid)).Where(Directory.Exists).ToList());
                break;
            default:
                watcher.Watch([]);
                break;
        }
    }

    /// <summary>Re-reads the folder and every expanded sub-folder after a change on disk (or F5).</summary>
    private Task? refreshing;
    private bool refreshAgain;
    private DateTime lastRefreshAt;
    private Microsoft.UI.Dispatching.DispatcherQueueTimer? changeRefresh;

    /// <summary>
    /// A change on disk: refresh, but at most about once a second. A folder being written to (a download, a build, a
    /// log) used to refresh several times a second, each a full re-read, sort and diff of every row.
    /// </summary>
    private void RefreshForChange()
    {
        var wait = TimeSpan.FromSeconds(1) - (DateTime.UtcNow - lastRefreshAt);
        if (wait <= TimeSpan.Zero) { _ = RefreshAsync(); return; }
        if (changeRefresh is null)
        {
            changeRefresh = DispatcherQueue.CreateTimer();
            changeRefresh.IsRepeating = false;
            changeRefresh.Tick += (_, _) => _ = RefreshAsync();
        }
        if (changeRefresh.IsRunning) return;
        changeRefresh.Interval = wait;
        changeRefresh.Start();
    }

    /// <summary>Re-reads the shown folder and its expanded sub-folders. One at a time: a request while one runs makes
    /// it run once more when done (and waits for that), instead of several reads racing each other.</summary>
    private Task RefreshAsync()
    {
        if (refreshing is { } cycle)
        {
            refreshAgain = true; // the running cycle reads once more before it completes
            return cycle;
        }
        var started = RefreshCycleAsync();
        // A cycle that finished at once (nothing to read) has already cleared the field: don't park it there.
        if (!started.IsCompleted) refreshing = started;
        return started;
    }

    private async Task RefreshCycleAsync()
    {
        try
        {
            do
            {
                refreshAgain = false;
                await RefreshOnceAsync();
            } while (refreshAgain);
        }
        finally
        {
            refreshing = null;
            lastRefreshAt = DateTime.UtcNow;
        }
    }

    private async Task RefreshOnceAsync()
    {
        if (tree.Folder is not { } folder || Location.KindOf(folder) == LocationKind.Search) return;
        var expanded = tree.ExpandedPaths.ToList();
        bool hidden = settings.ShowHidden;
        var rootTask = Places.ReadAsync(folder, hidden, default);
        var childTasks = expanded.Select(p => (p, Places.ReadAsync(p, hidden, default))).ToList();
        var root = await rootTask;
        var children = new List<(string Path, ReadResult Result)>();
        foreach (var (p, t) in childTasks) children.Add((p, await t));
        if (!string.Equals(tree.Folder, folder, StringComparison.OrdinalIgnoreCase)) return; // navigated meanwhile
        unsafeHere = root.Unsafe;

        if (root.Status == ReadStatus.NotFound && Location.KindOf(folder) is LocationKind.Folder or LocationKind.Zip)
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
        if (Location.KindOf(folder) is LocationKind.Folder or LocationKind.Zip) freeBytes = await Task.Run(() => FreeSpace(folder));
        UpdateStatus();
        UpdatePathBar();
        WatchVisibleFolders();
    }

    partial void OnShowHiddenChanged() => _ = RefreshAsync();

    partial void OnSortChanged()
    {
        tree.Sort(currentSort);
        SyncRows();
        UpdateHeaderChevrons();
    }

    partial void GetSelectedPath(ref string? path)
    {
        if (ActiveList.SelectedItem is RowVm { IsNote: false } vm) path = vm.Entry.Path;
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
            var selected = forceReset ? [] : ActiveList.SelectedItems.OfType<RowVm>().Select(r => r.Key).ToHashSet();
            foreach (var old in rows) old.Discarded = true;
            rows = new ObservableCollection<RowVm>(next.Select(r => new RowVm(r)));
            BindRows();
            foreach (var vm in rows.Where(r => selected.Contains(r.Key))) ActiveList.SelectedItems.Add(vm);
        }
        else
        {
            foreach (int i in plan.RemoveAt) { rows[i].Discarded = true; rows.RemoveAt(i); }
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
        // Under group headers the bands start again in each group; headers themselves have none.
        int n = 0;
        foreach (var vm in rows)
        {
            if (vm.Row.Note == RowNote.Group) { vm.IsBand = false; n = 0; continue; }
            vm.IsBand = n++ % 2 == 1;
        }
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
        vm.FitName(NameTextWidth(vm), Measure);
        if (!vm.IconRequested && !vm.IsNote) LoadIcon(vm);
        LoadTags(vm);
        RequestFolderSize(vm);
        if (columns.NeedsMedia) LoadMedia(vm);
        if (columns.NeedsOwner) LoadOwner(vm);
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
                if (Location.KindOf(entry.Path) != LocationKind.Folder) return;
                // A badge from OneDrive, Git or another app replaces the shared icon for this one item.
                if (!entry.IsFolder && !vm.CloudRequested) // from the attributes read with the folder: no disk call per row
                {
                    vm.CloudRequested = true;
                    vm.Cloud = Binder.Core.Polish.CloudFiles.State(entry.Attributes, Binder.Core.Polish.CloudFiles.InSyncRoot(entry.Path));
                }
                if (vm.Discarded) return;
                if (await IconProvider.GetWithOverlayAsync(entry.Path, entry.IsFolder, () => !vm.Discarded) is { } badged && !vm.Discarded) vm.Icon = IconImages.ToImageSource(badged);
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
                    var r = await Places.ReadAsync(dir, settings.ShowHidden, walk.Token);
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
        string path = vm.Entry.Path;
        bool insideZip = Location.KindOf(path) == LocationKind.Zip && !path.EndsWith(".zip", StringComparison.OrdinalIgnoreCase);
        if (vm.Entry.IsFolder || (!insideZip && path.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) && File.Exists(path)))
        {
            NavigateTo(path); // folders, and ZIP archives browsed like folders
            return;
        }
        if (Location.IsRemote(path))
        {
            // An editable copy in a temporary folder: each save goes back to the server (asking first if it changed there).
            Fire(async () =>
            {
                if (await operations.OpenForEditAsync(path) is not { } edit) return;
                WatchRemoteEdit(edit);
                if (Launcher.Open(edit.LocalFile) is { } remoteError) ShowBanner(remoteError);
                else ShowBanner($"Editing a copy of “{edit.Remote.Name}”: saving it updates the server.");
            });
            return;
        }
        if (insideZip)
        {
            Fire(async () =>
            {
                string extracted = await ZipReader.ExtractForOpenAsync(path, default);
                if (Launcher.Open(extracted) is { } zipError) ShowBanner(zipError);
            });
            return;
        }
        if (Launcher.Open(path) is { } error) ShowBanner(error);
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
        // While a selection box is out, every row it touches changes the selection: the status bar, path bar,
        // previews and menubar catch up a few times a second, and once more when the box is let go.
        if (marqueeActive) { ScheduleSelectionSettled(); return; }
        // Once per burst: Select All, Invert Selection and Select by Pattern add items one at a time, and each raised
        // a full status/path bar/preview update. Queued behind the input, so a single click still updates at once.
        if (settlePending) return;
        settlePending = true;
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () => { settlePending = false; SelectionSettled(); });
    }

    private bool settlePending;

    private void SelectionSettled()
    {
        UpdateStatus();
        UpdatePathBar();
        UpdateGalleryPreview();
        SchedulePreviewPane();
    }

    private Microsoft.UI.Dispatching.DispatcherQueueTimer? selectionSettle;

    private void ScheduleSelectionSettled()
    {
        if (selectionSettle is null)
        {
            selectionSettle = DispatcherQueue.CreateTimer();
            selectionSettle.Interval = TimeSpan.FromMilliseconds(120);
            selectionSettle.IsRepeating = false;
            selectionSettle.Tick += (_, _) => SelectionSettled();
        }
        if (!selectionSettle.IsRunning) selectionSettle.Start(); // throttle, not debounce: it keeps updating while dragging
    }

    private void UpdateStatus()
    {
        // From the rows' own IsSelected (kept by FileListSelectionChanged), not one WinRT call per selected item.
        int total = 0, selected = 0;
        foreach (var r in rows)
            if (!r.IsNote) { total++; if (r.IsSelected) selected++; }
        StatusLine.Text = StatusText.Build(selected, total, freeBytes, CultureInfo.CurrentCulture) + (searching ? " — searching…" : "")
            + (unsafeHere.Count == 0 ? "" : $" · {unsafeHere.Count} hidden: names Binder can't use safely");
        ToolTipService.SetToolTip(StatusLine, unsafeHere.Count == 0 ? null
            : "Left out because a name holds a line break, a slash or other characters Binder won't act on:\n" + string.Join("\n", unsafeHere.Take(20)) + (unsafeHere.Count > 20 ? $"\n…and {unsafeHere.Count - 20} more" : ""));
        MenubarChanged();
    }

    private void HeaderClick(object sender, RoutedEventArgs e) =>
        SortByHeader(Enum.Parse<SortColumn>((string)((FrameworkElement)sender).Tag));

    private void SortByHeader(SortColumn column)
    {
        var s = currentSort;
        ApplySort(s.Column == column ? s with { Ascending = !s.Ascending } : new SortSpec(column, true));
    }

    private void UpdateHeaderChevrons()
    {
        var s = currentSort;
        string glyph = s.Ascending ? "" : "";
        foreach (var (column, chevron) in sortChevrons) chevron.Glyph = s.Column == column ? glyph : "";
    }
}
