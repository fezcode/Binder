using Binder.Core.Places;
using Binder.Core.Polish;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace Binder;

/// <summary>Finder-style colour tags: dots after names, a Tags menu (toolbar and item menu).</summary>
public sealed partial class MainWindow
{
    private static readonly Dictionary<TagColor, Windows.UI.Color> TagColors = new()
    {
        [TagColor.Red] = Rgb(0xFF, 0x5F, 0x57),
        [TagColor.Orange] = Rgb(0xFF, 0x9F, 0x0A),
        [TagColor.Yellow] = Rgb(0xFF, 0xD6, 0x0A),
        [TagColor.Green] = Rgb(0x30, 0xD1, 0x58),
        [TagColor.Blue] = Rgb(0x0A, 0x84, 0xFF),
        [TagColor.Purple] = Rgb(0xBF, 0x5A, 0xF2),
        [TagColor.Gray] = Rgb(0x98, 0x98, 0x9D),
    };
    private static readonly Dictionary<TagColor, Brush> TagBrushCache = TagColors.ToDictionary(p => p.Key, p => (Brush)new SolidColorBrush(p.Value));

    private static Windows.UI.Color Rgb(byte r, byte g, byte b) => Windows.UI.Color.FromArgb(255, r, g, b);

    /// <summary>Reads a realized row's tags off the UI thread (real folders only).</summary>
    private void LoadTags(RowVm vm)
    {
        if (vm.TagsRequested || vm.IsNote) return;
        vm.TagsRequested = true;
        string path = vm.Entry.Path;
        if (Location.KindOf(path) != LocationKind.Folder) return;
        _ = Apply();
        async Task Apply()
        {
            var tags = await Task.Run(() =>
            {
                var read = Tags.Read(path);
                if (read.Count > 0) TagIndex.Default.Record(path, read); // tagged items found anywhere join the sidebar's Tags
                return read;
            });
            ShowTags(vm, tags);
        }
    }

    private bool CanTagSelection => CurrentKind is LocationKind.Folder or LocationKind.Search or LocationKind.Recents or LocationKind.Tag
        && rows.Any(r => r.IsSelected && !r.IsNote);

    /// <summary>The seven colours, checked when every selected item has that tag; plus "Remove All Tags".</summary>
    private void FillTagMenu(IList<MenuFlyoutItemBase> items)
    {
        var selected = rows.Where(r => r.IsSelected && !r.IsNote).ToList();
        // Rows not yet shown (e.g. after Ctrl+A in a big folder) count as untagged until their tags are read.
        var current = selected.Select(r => r.TagList).ToList();
        foreach (var color in Enum.GetValues<TagColor>())
        {
            var item = new ToggleMenuFlyoutItem
            {
                Text = color.ToString(),
                IsChecked = current.Count > 0 && current.All(t => t.Contains(color)),
                Icon = new FontIcon { Glyph = "", Foreground = TagBrushCache[color], FontFamily = (FontFamily)Application.Current.Resources["IconFont"] },
            };
            var c = color;
            item.Click += (_, _) => SetTag(selected, c, item.IsChecked);
            items.Add(item);
        }
        items.Add(new MenuFlyoutSeparator());
        var clear = new MenuFlyoutItem { Text = "Remove All Tags", IsEnabled = current.Any(t => t.Count > 0) };
        clear.Click += (_, _) => ClearTags(selected);
        items.Add(clear);
    }

    private static void ShowTags(RowVm vm, IReadOnlyList<TagColor> tags)
    {
        vm.TagList = tags;
        vm.TagBrushes = tags.Select(t => TagBrushCache[t]).ToList();
    }

    /// <summary>Adds or removes one colour on every target; the files are read and written off the UI thread.</summary>
    private async void SetTag(IReadOnlyList<RowVm> targets, TagColor color, bool on)
    {
        var paths = targets.Select(r => r.Entry.Path).ToList();
        var results = await Task.Run(() => paths.Select(path =>
        {
            var tags = Tags.Read(path).ToList();
            tags.Remove(color);
            if (on) tags.Add(color);
            if (!Tags.Write(path, tags)) return null;
            TagIndex.Default.Record(path, tags);
            return tags;
        }).ToList());
        int failed = 0;
        for (int i = 0; i < targets.Count; i++)
        {
            if (results[i] is { } tags) ShowTags(targets[i], tags);
            else failed++;
        }
        if (failed > 0) ShowBanner(failed == targets.Count ? "Tags can't be saved here." : $"Tags couldn't be saved for {failed} item(s).");
        if (CurrentKind == LocationKind.Tag) _ = RefreshAsync(); // an item may have left this tag
    }

    private async void ClearTags(IReadOnlyList<RowVm> targets)
    {
        var paths = targets.Select(r => r.Entry.Path).ToList();
        var ok = await Task.Run(() => paths.Select(p =>
        {
            bool written = Tags.Write(p, []);
            if (written) TagIndex.Default.Record(p, []);
            return written;
        }).ToList());
        int failed = 0;
        for (int i = 0; i < targets.Count; i++)
        {
            if (ok[i]) ShowTags(targets[i], []);
            else failed++;
        }
        if (failed > 0) ShowBanner($"Tags couldn't be removed from {failed} item(s).");
        if (CurrentKind == LocationKind.Tag) _ = RefreshAsync();
    }

    private void TagsButtonClick(object sender, RoutedEventArgs e)
    {
        if (!CanTagSelection) { ShowBanner("Select items to tag."); return; }
        var menu = new MenuFlyout { Placement = Microsoft.UI.Xaml.Controls.Primitives.FlyoutPlacementMode.BottomEdgeAlignedRight };
        FillTagMenu(menu.Items);
        menu.ShowAt((FrameworkElement)sender);
    }
}
