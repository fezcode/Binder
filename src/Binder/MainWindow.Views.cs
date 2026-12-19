using Binder.Core.Model;
using Binder.Core.Places;
using Binder.Core.Polish;
using Binder.Core.Settings;
using Binder.Imaging;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace Binder;

/// <summary>
/// List, Icons, Columns and Gallery views. All four show the same rows (the current folder), so selection,
/// commands, menus and drag-and-drop work identically; only List view expands folders in place.
/// </summary>
public sealed partial class MainWindow
{
    private ListView? columnLast; // the current folder's column in Columns view

    // This window's view of the folder on screen: each folder remembers its own (settings.FolderViews), and
    // folders without one use the defaults (settings.View, Sort, GroupBy).
    private ViewMode currentView;
    private SortSpec currentSort = SortSpec.Default;
    private GroupBy currentGroup;

    /// <summary>The folder being read after a navigation, until it's shown (then null).</summary>
    private string? loadingFolder;

    /// <summary>
    /// Remembers one changed setting (view, sort or grouping) for the folder: the one being opened if a change comes
    /// while it loads (so it shows the change, and the folder being left keeps its own), otherwise the one shown.
    /// Not for search results: each query is new.
    /// </summary>
    private void RememberCurrentView(Func<FolderView, FolderView> change)
    {
        if ((loadingFolder ?? tree.Folder) is { } folder && Location.KindOf(folder) != LocationKind.Search)
            settings.RememberView(folder, change(settings.ViewFor(folder)));
        SaveSettings();
    }

    /// <summary>The view a folder opens in here (see BinderSettings.ArrivalView: Columns stays Columns).</summary>
    private ViewMode ArrivalView(string folder) =>
        BinderSettings.ArrivalView(currentView, settings.HasOwnView(folder) ? settings.ViewFor(folder).View : null);

    /// <summary>Before a folder is shown: its remembered view, sort and grouping (or the defaults).</summary>
    private void TakeFolderView(string folder)
    {
        var v = settings.ViewFor(folder);
        currentSort = v.Sort;
        currentGroup = v.Group;
        tree.Sort(currentSort);
        tree.SetGroup(ArrivalView(folder) == ViewMode.List ? currentGroup : GroupBy.None);
        SyncToolbarMenus();
        SyncGroupMenu();
    }

    private void SyncGroupMenu()
    {
        GroupNone.IsChecked = currentGroup == GroupBy.None;
        GroupKind.IsChecked = currentGroup == GroupBy.Kind;
        GroupDate.IsChecked = currentGroup == GroupBy.DateModified;
        GroupSize.IsChecked = currentGroup == GroupBy.Size;
        GroupMenu.IsEnabled = currentView == ViewMode.List;
        MenubarChanged();
    }

    private void GroupByClick(object sender, RoutedEventArgs e) =>
        SetGroup(Enum.Parse<GroupBy>((string)((FrameworkElement)sender).Tag));

    private void SetGroup(GroupBy by)
    {
        currentGroup = by;
        tree.SetGroup(currentView == ViewMode.List ? currentGroup : GroupBy.None);
        SyncRows();
        SyncGroupMenu();
        var group = currentGroup;
        RememberCurrentView(v => v with { Group = group });
    }

    /// <summary>The control showing the current folder's rows in the active view.</summary>
    private ListViewBase ActiveList => currentView switch
    {
        ViewMode.Icons => IconGrid,
        ViewMode.Gallery => GalleryStrip,
        ViewMode.Columns when columnLast is not null => columnLast,
        _ => FileList,
    };

    private void ConfigureViews() => ApplyView(currentView, save: false);

    private void ViewMenuClick(object sender, RoutedEventArgs e) =>
        ApplyView(Enum.Parse<ViewMode>((string)((FrameworkElement)sender).Tag), save: true);

    /// <summary>After a navigation: Columns view rebuilds its columns; Gallery shows the first item.</summary>
    private void OnViewNavigated()
    {
        if (currentView == ViewMode.Columns) { BuildColumns(); BindRows(); }
        UpdateGalleryPreview();
    }

    /// <summary>Small icons for rows shown outside List view (its own loader only runs while it is visible).</summary>
    private void SmallIconContainerContentChanging(ListViewBase sender, ContainerContentChangingEventArgs args)
    {
        if (args.InRecycleQueue || args.Item is not RowVm { IsNote: false } vm) return;
        if (!vm.IconRequested) LoadIcon(vm);
        LoadTags(vm);
    }

    private void ApplyView(ViewMode mode, bool save)
    {
        var keep = SelectedPaths();
        // Hidden lists must not keep a selection that commands (Enter, Space, the path bar) could act on.
        FileList.SelectedItems.Clear();
        IconGrid.SelectedItems.Clear();
        GalleryStrip.SelectedItems.Clear();
        columnLast?.SelectedItems.Clear();
        foreach (var vm in rows) vm.IsSelected = false;
        currentView = mode;
        if (save) RememberCurrentView(v => v with { View = mode });
        tree.SetGroup(mode == ViewMode.List ? currentGroup : GroupBy.None); // groups are a List view feature
        if (mode != ViewMode.List)
        {
            // Only List view expands folders in place: the others show the folder's own items.
            foreach (var path in tree.ExpandedPaths.ToList()) tree.Collapse(path);
            SyncRows();
        }
        FileList.Visibility = mode == ViewMode.List ? Visibility.Visible : Visibility.Collapsed;
        ListHeaderHost.Visibility = mode == ViewMode.List ? Visibility.Visible : Visibility.Collapsed;
        IconGrid.Visibility = mode == ViewMode.Icons ? Visibility.Visible : Visibility.Collapsed;
        ColumnsHost.Visibility = mode == ViewMode.Columns ? Visibility.Visible : Visibility.Collapsed;
        GalleryHost.Visibility = mode == ViewMode.Gallery ? Visibility.Visible : Visibility.Collapsed;
        if (mode == ViewMode.Columns) BuildColumns();
        SyncDrivesPage();
        BindRows();
        SyncViewMenu();
        SyncGroupMenu();
        SyncIconSizeSlider();
        if (mode == ViewMode.Icons) SizeTileGrid();
        SelectPaths(keep);
        UpdateGalleryPreview();
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () => ActiveList.Focus(FocusState.Programmatic));
    }

    /// <summary>Points every view at the current row collection (after a rebuild).</summary>
    private void BindRows()
    {
        FileList.ItemsSource = rows;
        IconGrid.ItemsSource = currentView == ViewMode.Icons ? rows : null;
        GalleryStrip.ItemsSource = currentView == ViewMode.Gallery ? rows : null;
        if (columnLast is not null) columnLast.ItemsSource = currentView == ViewMode.Columns ? rows : null;
    }

    /// <summary>Thumbnails and large icons for tiles, loaded as tiles appear.</summary>
    private void TileContainerContentChanging(ListViewBase sender, ContainerContentChangingEventArgs args)
    {
        if (args.InRecycleQueue || args.Item is not RowVm vm || vm.IsNote) return;
        LoadTags(vm);
        LoadLargeIcon(vm);
    }

    private static readonly HashSet<string> RemoteThumbnailTypes = new(StringComparer.OrdinalIgnoreCase) { ".jpg", ".jpeg", ".png", ".gif", ".bmp", ".webp", ".heic", ".tif", ".tiff" };
    private static readonly SemaphoreSlim RemoteThumbnailSlots = new(2, 2);

    private void LoadLargeIcon(RowVm vm)
    {
        if (vm.LargeIconRequested) return;
        vm.LargeIconRequested = true;
        string path = vm.Entry.Path;
        int pixels = ThumbnailPixels;
        _ = Load();
        async Task Load()
        {
            // The icon first: it's shared by every file of a type and cached, so tiles fill in at once. Then the real
            // thumbnail, which can take a while (a folder's is drawn from what's inside it), replaces it when it's ready.
            var icon = await icons.GetAsync(path, vm.Entry.IsFolder, pixels > 96 ? 256 : 48);
            if (vm.Discarded) return;
            if (vm.LargeIcon is null) vm.LargeIcon = IconImages.ToImageSource(icon);
            if (Location.KindOf(path) == LocationKind.Zip) return;
            if (Location.IsRemote(path))
            {
                // Server pictures only when the user turned it on: drawing one means downloading it.
                if (!settings.ServerThumbnails || !RemoteThumbnailTypes.Contains(Path.GetExtension(path)) || vm.Entry.Size is not (> 0 and <= 10_000_000)) return;
                await RemoteThumbnailSlots.WaitAsync();
                string? local;
                try { local = vm.Discarded ? null : await RemoteGate.FetchCopyAsync(path, $"{path}|{vm.Entry.Modified.Ticks}|{vm.Entry.Size}", default); }
                finally { RemoteThumbnailSlots.Release(); }
                if (local is null || vm.Discarded) return;
                path = local;
            }
            if (await Thumbnails.GetThumbnailOnlyAsync(path, pixels, () => !vm.Discarded) is { } thumb && !vm.Discarded)
                vm.LargeIcon = IconImages.ToImageSource(thumb);
        }
    }

    // ---- Columns ----------------------------------------------------------------------------------------

    /// <summary>Up to two ancestor columns (with the next folder highlighted), then the current folder.</summary>
    private void BuildColumns()
    {
        ColumnsPanel.Children.Clear();
        columnLast = null;
        if (tree.Folder is not { } folder) return;
        if (Location.IsWritable(folder))
        {
            var chain = new List<string>();
            for (string? p = Locations.ParentOf(folder); p is not null && chain.Count < 2; p = Locations.ParentOf(p))
                chain.Insert(0, p);
            string next = folder;
            for (int i = chain.Count - 1; i >= 0; i--)
            {
                ColumnsPanel.Children.Insert(0, ColumnFrame(chain[i], AncestorColumn(chain[i], next)));
                next = chain[i];
            }
        }
        columnLast = NewColumn(active: true);
        columnLast.SelectionMode = ListViewSelectionMode.Extended;
        columnLast.SelectionChanged += FileListSelectionChanged;
        columnLast.SelectionChanged += (_, _) => UpdateColumnPreview();
        // Finder: a click (or arrow key) on a folder opens it as the next column. Only for the user's own picks:
        // a folder Binder selects after an operation (new folder, rename) must not open by itself. Only a plain
        // left click is a pick: a right click selects the folder for its menu, and opening it then rebuilt the
        // columns and took the menu away; Ctrl/Shift clicks add to the selection.
        columnLast.AddHandler(UIElement.PointerPressedEvent, new Microsoft.UI.Xaml.Input.PointerEventHandler((s, p) =>
        {
            bool plainLeft = p.GetCurrentPoint((UIElement)s).Properties.IsLeftButtonPressed
                && !Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(Windows.System.VirtualKey.Control).HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down)
                && !Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(Windows.System.VirtualKey.Shift).HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);
            columnPick = plainLeft ? ColumnPick.Click : ColumnPick.None;
        }), true);
        columnLast.AddHandler(UIElement.KeyDownEvent, new Microsoft.UI.Xaml.Input.KeyEventHandler((_, k) =>
            columnPick = k.Key is Windows.System.VirtualKey.Up or Windows.System.VirtualKey.Down or Windows.System.VirtualKey.Home or Windows.System.VirtualKey.End
                ? ColumnPick.Key : ColumnPick.None), true);
        columnLast.SelectionChanged += (_, _) => ScheduleColumnOpen();
        columnLast.DoubleTapped += FileListDoubleTapped;
        columnLast.RightTapped += FileListRightTapped;
        columnLast.PreviewKeyDown += FileListPreviewKeyDown;
        columnLast.ContainerContentChanging += SmallIconContainerContentChanging;
        columnLast.CanDragItems = true;
        columnLast.AllowDrop = true;
        columnLast.DragItemsStarting += FileListDragItemsStarting;
        columnLast.DragOver += FileListDragOver;
        columnLast.Drop += FileListDrop;
        columnLast.DragLeave += FileListDragLeave;
        columnLast.ItemTemplate = ColumnTemplate();
        columnLast.ItemsSource = rows;
        ColumnsPanel.Children.Add(ColumnFrame(folder, columnLast));
        ColumnsPanel.Children.Add(new Border { Width = 260, CornerRadius = new CornerRadius(12), Background = ColumnBackground, Child = new StackPanel { Padding = new Thickness(16), Spacing = 10 } });
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () => ColumnsHost.ChangeView(ColumnsHost.ScrollableWidth, null, null, true));
    }

    private static Brush ColumnBackground => (Brush)Application.Current.Resources["ColumnBackground"];

    private enum ColumnPick { None, Click, Key }
    private ColumnPick columnPick;
    private DispatcherTimer? columnOpen;

    /// <summary>One folder picked by the user in the last column opens as the next column: at once for a click, after
    /// a moment for the arrow keys (so running down a list doesn't open every folder on the way).</summary>
    private void ScheduleColumnOpen()
    {
        columnOpen?.Stop();
        var pick = columnPick;
        columnPick = ColumnPick.None;
        if (pick == ColumnPick.None || columnLast?.SelectedItems.Count != 1 || columnLast.SelectedItem is not RowVm { IsNote: false, Entry.IsFolder: true } vm) return;
        string folder = vm.Entry.Path;
        if (pick == ColumnPick.Click)
        {
            // After the selection change has finished; the columns are rebuilt for the new folder.
            DispatcherQueue.TryEnqueue(() =>
            {
                if (currentView == ViewMode.Columns && columnLast?.SelectedItem is RowVm { Entry.Path: var p } && p == folder) NavigateTo(folder);
            });
            return;
        }
        columnOpen ??= new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        columnOpen.Tick -= ColumnOpenTick;
        columnOpen.Tick += ColumnOpenTick;
        columnOpen.Start();
        void ColumnOpenTick(object? s, object e)
        {
            columnOpen!.Stop();
            columnOpen.Tick -= ColumnOpenTick;
            if (currentView == ViewMode.Columns && columnLast?.SelectedItem is RowVm { Entry.Path: var p } && p == folder) NavigateTo(folder);
        }
    }

    /// <summary>
    /// A column's list, with Binder's selection instead of the stock one: the current folder's column shows its
    /// selection as the accent pill with <c>SelectedText</c>; an ancestor column marks the open folder in grey with
    /// ordinary text (Finder's inactive selection). The brushes are the shared theme brushes, so they follow theme
    /// and accent changes.
    /// </summary>
    private static ListView NewColumn(bool active)
    {
        var list = new ListView { Padding = new Thickness(4, 0, 4, 4), ItemContainerTransitions = [] };
        object Res(string key) => Application.Current.Resources[key];
        var fill = Res(active ? "AccentBrush" : "TileSelected");
        var text = Res(active ? "SelectedText" : "PrimaryText");
        list.Resources["ListViewItemBackgroundSelected"] = fill;
        list.Resources["ListViewItemBackgroundSelectedPointerOver"] = fill;
        list.Resources["ListViewItemBackgroundSelectedPressed"] = fill;
        list.Resources["ListViewItemBackgroundPointerOver"] = Res("RowHover");
        list.Resources["ListViewItemBackgroundPressed"] = Res("RowHover");
        list.Resources["ListViewItemForeground"] = Res("PrimaryText");
        list.Resources["ListViewItemForegroundPointerOver"] = Res("PrimaryText");
        list.Resources["ListViewItemForegroundSelected"] = text;
        list.Resources["ListViewItemForegroundSelectedPointerOver"] = text;
        list.Resources["ListViewItemForegroundSelectedPressed"] = text;
        list.Resources["ListViewItemSelectionIndicatorVisualEnabled"] = false;
        list.Resources["ListViewItemCornerRadius"] = new CornerRadius(7);
        return list;
    }

    /// <summary>
    /// A column card: the folder's name on top (full path in the tooltip), the list below, and a grip on the
    /// right edge that resizes the column. The new width is saved and used for every column from then on.
    /// </summary>
    private Grid ColumnFrame(string folder, ListView list)
    {
        var card = new Grid { Width = settings.ColumnViewWidth, CornerRadius = new CornerRadius(12), Background = ColumnBackground };
        card.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        card.RowDefinitions.Add(new RowDefinition());
        var header = new TextBlock
        {
            Text = ColumnTitle(folder),
            Margin = new Thickness(14, 9, 14, 5),
            FontSize = 12,
            FontFamily = (FontFamily)Application.Current.Resources["UiFontSemiBold"],
            Foreground = (Brush)Application.Current.Resources["SecondaryText"],
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        ToolTipService.SetToolTip(header, folder);
        card.Children.Add(header);
        Grid.SetRow(list, 1);
        card.Children.Add(list);

        // The grip sits in the gap between cards, so it never covers the list's scroll bar.
        var grip = new Controls.Splitter { Width = 8 };
        grip.Children.Add(new Border
        {
            Width = 2, Height = 28, CornerRadius = new CornerRadius(1),
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            Background = (Brush)Application.Current.Resources["Grip"],
        });
        double start = 0;
        grip.DragStarted += () => start = card.ActualWidth;
        grip.Dragged += dx => card.Width = Math.Clamp(start + dx, BinderSettings.MinColumnViewWidth, BinderSettings.MaxColumnViewWidth);
        grip.DragCompleted += () =>
        {
            settings.ColumnViewWidth = card.Width;
            SaveSettings();
        };

        var frame = new Grid();
        frame.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        frame.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        frame.Children.Add(card);
        Grid.SetColumn(grip, 1);
        frame.Children.Add(grip);
        return frame;
    }

    /// <summary>"Local Disk (C:)" for a drive root, otherwise the folder's own name.</summary>
    private static string ColumnTitle(string folder) =>
        Location.KindOf(folder) == LocationKind.Folder && !folder.StartsWith(@"\\") && Path.GetPathRoot(folder) is { } root
            && string.Equals(root.TrimEnd('\\'), folder.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)
            ? Core.Sidebar.SidebarModel.DriveTitle(root)
            : Location.Title(folder);

    private ListView AncestorColumn(string folder, string highlighted)
    {
        var column = NewColumn(active: false);
        column.SelectionMode = ListViewSelectionMode.Single;
        column.ItemTemplate = ColumnTemplate();
        column.ContainerContentChanging += SmallIconContainerContentChanging;
        _ = Fill();
        return column;

        async Task Fill()
        {
            var result = await Places.ReadAsync(folder, settings.ShowHidden, default);
            var items = result.Entries.OrderBy(e => e, Comparer<FileEntry>.Create(currentSort.Compare)).Select(e => new RowVm(new TreeRow(e, 0, false, RowNote.None))).ToList();
            column.ItemsSource = items;
            if (items.FirstOrDefault(v => string.Equals(v.Entry.Path.TrimEnd('\\'), highlighted.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)) is { } on)
            {
                column.SelectedItem = on;
                // Before layout ScrollIntoView does nothing, so also scroll once the column is on screen.
                column.ScrollIntoView(on, ScrollIntoViewAlignment.Leading);
                column.Loaded += (_, _) => column.ScrollIntoView(on, ScrollIntoViewAlignment.Leading);
                column.LayoutUpdated += ScrollOnce;
                void ScrollOnce(object? s, object e)
                {
                    if (column.ActualHeight <= 0) return;
                    column.LayoutUpdated -= ScrollOnce;
                    column.ScrollIntoView(on, ScrollIntoViewAlignment.Leading);
                }
            }
            column.SelectionChanged += (_, _) =>
            {
                if (column.SelectedItem is RowVm { Entry.IsFolder: true } picked && !string.Equals(picked.Entry.Path, highlighted, StringComparison.OrdinalIgnoreCase))
                    NavigateTo(picked.Entry.Path);
            };
        }
    }

    private static DataTemplate ColumnTemplate() => (DataTemplate)Microsoft.UI.Xaml.Markup.XamlReader.Load(
        """
        <DataTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
            <Grid Height="26" ColumnSpacing="8">
                <Grid.ColumnDefinitions>
                    <ColumnDefinition Width="Auto" /><ColumnDefinition Width="*" /><ColumnDefinition Width="Auto" />
                </Grid.ColumnDefinitions>
                <Image Source="{Binding Icon}" Width="16" Height="16" VerticalAlignment="Center" />
                <TextBlock Grid.Column="1" Text="{Binding ShortName}" VerticalAlignment="Center" TextTrimming="CharacterEllipsis" FontSize="13" Visibility="{Binding NameVisibility}" />
                <TextBox Grid.Column="1" Visibility="{Binding RenameVisibility}" Height="22" MinHeight="22" Padding="6,1,6,0" FontSize="13"
                         CornerRadius="6" VerticalAlignment="Center" BorderThickness="1" />
                <FontIcon Grid.Column="2" Glyph="&#xE76C;" FontSize="9" Opacity="{Binding ChevronOpacity}" FontFamily="Segoe Fluent Icons" />
            </Grid>
        </DataTemplate>
        """);

    /// <summary>The preview column: what the selected file is.</summary>
    private void UpdateColumnPreview()
    {
        if (ColumnsPanel.Children.LastOrDefault() is not Border { Child: StackPanel panel }) return;
        panel.Children.Clear();
        // A folder's preview is the next column, which opens for it; a card for it only flashed up first.
        if (columnLast?.SelectedItem is not RowVm { IsNote: false } vm || vm.Entry.IsFolder) return;
        var image = new Image { Width = 200, Height = 200, Stretch = Stretch.Uniform };
        panel.Children.Add(image);
        panel.Children.Add(new TextBlock { Text = vm.Entry.Name, FontSize = 14, TextWrapping = TextWrapping.Wrap, FontFamily = (FontFamily)Application.Current.Resources["UiFontSemiBold"] });
        panel.Children.Add(new TextBlock { Text = $"{vm.KindText}\n{vm.SizeText}\nModified {vm.DateText}", Foreground = (Brush)Application.Current.Resources["SecondaryText"], FontSize = 12, TextWrapping = TextWrapping.Wrap });
        _ = Load();
        async Task Load()
        {
            var img = await Thumbnails.GetAsync(vm.Entry.Path, 256) ?? await icons.GetAsync(vm.Entry.Path, vm.Entry.IsFolder, 48);
            image.Source = IconImages.ToImageSource(img);
        }
    }

    // ---- Gallery ----------------------------------------------------------------------------------------

    private void UpdateGalleryPreview()
    {
        if (currentView != ViewMode.Gallery) return;
        var vm = GalleryStrip.SelectedItem as RowVm ?? rows.FirstOrDefault(r => !r.IsNote);
        GalleryImage.Source = null;
        GalleryCaption.Text = vm is null ? "" : $"{vm.Entry.Name}  ·  {vm.KindText}  ·  {vm.SizeText}";
        if (vm is null) return;
        string path = vm.Entry.Path;
        _ = Load();
        async Task Load()
        {
            var img = await Thumbnails.GetAsync(path, 1024) ?? await icons.GetAsync(path, vm.Entry.IsFolder, 256);
            if ((GalleryStrip.SelectedItem as RowVm ?? rows.FirstOrDefault(r => !r.IsNote))?.Entry.Path == path) GalleryImage.Source = IconImages.ToImageSource(img);
        }
    }

    private void SyncViewMenu()
    {
        ViewList.IsChecked = currentView == ViewMode.List;
        ViewIcons.IsChecked = currentView == ViewMode.Icons;
        ViewColumns.IsChecked = currentView == ViewMode.Columns;
        ViewGallery.IsChecked = currentView == ViewMode.Gallery;
        MenubarChanged();
    }
}
