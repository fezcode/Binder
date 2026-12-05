using Binder.Core.Settings;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;

namespace Binder;

/// <summary>The Icons view's size slider (status bar): tiles and their thumbnails follow it.</summary>
public sealed partial class MainWindow
{
    private TileLayout tiles = null!;
    private bool iconSizeReady;
    private Microsoft.UI.Dispatching.DispatcherQueueTimer? iconSizeSave;

    private void ConfigureIconSize()
    {
        tiles = (TileLayout)Root.Resources["Tiles"];
        tiles.Set(settings.IconSize);
        IconSizeSlider.Value = settings.IconSize;
        iconSizeReady = true;
        IconGrid.Loaded += (_, _) => SizeTileGrid();
    }

    /// <summary>The slider shows only in Icons view.</summary>
    private void SyncIconSizeSlider() =>
        IconSizeSlider.Visibility = currentView == ViewMode.Icons ? Visibility.Visible : Visibility.Collapsed;

    private void IconSizeChanged(object sender, RangeBaseValueChangedEventArgs e)
    {
        if (!iconSizeReady) return;
        double size = Math.Clamp(e.NewValue, BinderSettings.MinIconSize, BinderSettings.MaxIconSize);
        settings.IconSize = size;
        tiles.Set(size);
        SizeTileGrid();
        // Bigger tiles want sharper thumbnails: reload the shown ones at the new size.
        foreach (var vm in rows) vm.LargeIconRequested = false;
        foreach (var vm in rows) if (IconGrid.ContainerFromItem(vm) is not null) LoadLargeIcon(vm);
        iconSizeSave ??= CreateIconSizeSaver();
        iconSizeSave.Stop();
        iconSizeSave.Start();
    }

    /// <summary>The wrap grid sizes items once from the first; set the cell size explicitly so a change takes.</summary>
    private void SizeTileGrid()
    {
        if (IconGrid.ItemsPanelRoot is ItemsWrapGrid grid)
        {
            grid.ItemWidth = tiles.TileWidth + 8;
            grid.ItemHeight = tiles.TileHeight + 8;
        }
    }

    private Microsoft.UI.Dispatching.DispatcherQueueTimer CreateIconSizeSaver()
    {
        var timer = DispatcherQueue.CreateTimer();
        timer.Interval = TimeSpan.FromMilliseconds(500);
        timer.IsRepeating = false;
        timer.Tick += (_, _) => SaveSettings();
        return timer;
    }

    /// <summary>Thumbnail size to ask for: the tile's image size at the screen's scale, at least 96.</summary>
    private int ThumbnailPixels => (int)Math.Clamp(tiles.ImageSize * (Root.XamlRoot?.RasterizationScale ?? 1), 96, 512);
}
