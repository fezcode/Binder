using Binder.Core.Places;
using Binder.Core.Polish;
using Binder.Imaging;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.System;

namespace Binder;

/// <summary>
/// Quick Look (Space), as on the Mac: a large card with the item's name, kind and size, an Open button, and the
/// item itself: every page of a PDF, pictures at full resolution (both zoomable), video and audio that play, the
/// whole of a text file (selectable), or a large thumbnail or icon. Left/Right move through the folder; Up/Down and
/// Page Up/Down scroll; Ctrl+= / Ctrl+- / Ctrl+0 zoom; Space or Esc closes.
/// </summary>
public sealed partial class MainWindow
{
    private static readonly HashSet<string> QuickLookPictures = new(StringComparer.OrdinalIgnoreCase)
        { ".png", ".jpg", ".jpeg", ".gif", ".bmp", ".webp", ".tif", ".tiff", ".ico", ".heic", ".heif", ".jfif" };
    private static readonly HashSet<string> QuickLookMedia = new(StringComparer.OrdinalIgnoreCase)
        { ".mp4", ".mov", ".mkv", ".avi", ".wmv", ".webm", ".m4v", ".mp3", ".wav", ".m4a", ".flac", ".aac", ".ogg", ".wma", ".opus" };
    private const int QuickLookTextBytes = 2_000_000;
    private const int MaxPdfPages = 300;

    private int previewVersion;
    private ScrollViewer? previewScroller;   // the zoomable/scrollable view, when there is one
    private MediaPlayerElement? quickLookPlayer;
    private string? previewPath;

    private bool PreviewOpen => PreviewOverlay.Visibility == Visibility.Visible;

    private void TogglePreview()
    {
        if (PreviewOpen) { ClosePreview(); return; }
        if (Binder.Operations.Dialogs.IsOpen(Root.XamlRoot)) return;
        if (ActiveList.SelectedItem is not RowVm { IsNote: false } vm) return;
        PreviewOverlay.Visibility = Visibility.Visible;
        if (!passthrough.Contains(PreviewCard)) passthrough.Add(PreviewCard); // the toolbar strip under it must not drag the window
        PreviewCard.SizeChanged += PreviewCardSizeChanged;
        ShowPreview(vm);
    }

    private void PreviewCardSizeChanged(object sender, SizeChangedEventArgs e) => UpdateRegions();

    private void ClosePreview()
    {
        StopQuickLookMedia();
        PreviewBody.Children.Clear();
        previewScroller = null;
        PreviewOverlay.Visibility = Visibility.Collapsed;
        PreviewCard.SizeChanged -= PreviewCardSizeChanged;
        passthrough.Remove(PreviewCard);
        UpdateRegions();
        previewVersion++;
        ActiveList.Focus(FocusState.Programmatic);
    }

    private void PreviewOverlayTapped(object sender, TappedRoutedEventArgs e) => ClosePreview();
    private void PreviewCardTapped(object sender, TappedRoutedEventArgs e) => e.Handled = true; // clicks on the card don't close it
    private void PreviewCloseClick(object sender, RoutedEventArgs e) => ClosePreview();

    private void PreviewOpenClick(object sender, RoutedEventArgs e)
    {
        if (previewPath is null) return;
        string path = previewPath;
        ClosePreview();
        if (Binder.Core.Shell.Launcher.Open(path) is { } error) ShowBanner(error);
    }

    private void PreviewZoomInClick(object sender, RoutedEventArgs e) => ZoomPreview(1.25f);
    private void PreviewZoomOutClick(object sender, RoutedEventArgs e) => ZoomPreview(0.8f);
    private void PreviewFitClick(object sender, RoutedEventArgs e) => previewScroller?.ChangeView(0, 0, 1f);

    private void ZoomPreview(float by)
    {
        if (previewScroller is not { } s) return;
        float zoom = Math.Clamp(s.ZoomFactor * by, s.MinZoomFactor, s.MaxZoomFactor);
        s.ChangeView(s.HorizontalOffset * zoom / s.ZoomFactor, s.VerticalOffset * zoom / s.ZoomFactor, zoom);
    }

    /// <summary>Keys while Quick Look is open. Returns true if handled; other keys go to the card (copying selected text).</summary>
    private bool PreviewKey(VirtualKey key, bool ctrl)
    {
        if (!PreviewOpen) return false;
        switch (key)
        {
            case VirtualKey.Space when !TextBoxFocused:
            case VirtualKey.Escape:
                ClosePreview();
                return true;
            case (VirtualKey)187 or VirtualKey.Add when ctrl: ZoomPreview(1.25f); return true;        // Ctrl+=
            case (VirtualKey)189 or VirtualKey.Subtract when ctrl: ZoomPreview(0.8f); return true;    // Ctrl+-
            case VirtualKey.Number0 when ctrl: previewScroller?.ChangeView(0, 0, 1f); return true;
            case VirtualKey.Up or VirtualKey.Down or VirtualKey.PageUp or VirtualKey.PageDown when previewScroller is { } s && s.ScrollableHeight > 0:
                double step = key is VirtualKey.PageUp or VirtualKey.PageDown ? s.ViewportHeight * 0.9 : 80;
                s.ChangeView(null, s.VerticalOffset + (key is VirtualKey.Up or VirtualKey.PageUp ? -step : step), null);
                return true;
            case VirtualKey.Up or VirtualKey.Down or VirtualKey.Left or VirtualKey.Right:
                var items = rows.Where(r => !r.IsNote).ToList();
                int index = ActiveList.SelectedItem is RowVm current ? items.IndexOf(current) : -1;
                int next = Math.Clamp(index + (key is VirtualKey.Up or VirtualKey.Left ? -1 : 1), 0, items.Count - 1);
                if (items.Count > 0 && next != index)
                {
                    Select(items[next]);
                    ShowPreview(items[next]);
                }
                return true;
            default:
                return false;
        }
    }

    private void StopQuickLookMedia()
    {
        if (quickLookPlayer is null) return;
        quickLookPlayer.MediaPlayer?.Pause();
        (quickLookPlayer.Source as IDisposable)?.Dispose();
        quickLookPlayer.Source = null;
        quickLookPlayer = null;
    }

    private void ShowPreview(RowVm vm)
    {
        int version = ++previewVersion;
        var entry = vm.Entry;
        previewPath = Location.KindOf(entry.Path) is LocationKind.Zip or LocationKind.Remote ? null : entry.Path; // a server file is never read for a preview
        PreviewTitle.Text = entry.Name;
        PreviewSubtitle.Text = entry.IsFolder ? vm.KindText : $"{vm.KindText} · {vm.SizeText}";
        PreviewSmallIcon.Source = vm.Icon;
        PreviewOpenButton.Visibility = previewPath is null ? Visibility.Collapsed : Visibility.Visible;
        PreviewZoomTools.Visibility = Visibility.Collapsed;
        StopQuickLookMedia();
        previewScroller = null;
        PreviewBody.Children.Clear();

        bool inZip = previewPath is null;
        string ext = Path.GetExtension(entry.Name);
        _ = Load();

        async Task Load()
        {
            FrameworkElement? view = null;
            string? path = inZip ? null : entry.Path;
            // A server file is fetched only now, because the user asked to look at it, and only when it's small.
            if (Location.IsRemote(entry.Path) && !entry.IsFolder && entry.Size is <= 50_000_000)
            {
                path = await RemoteGate.FetchCopyAsync(entry.Path, null, default);
                if (version != previewVersion) return;
            }
            if (!entry.IsFolder && path is not null)
            {
                if (ext.Equals(".pdf", StringComparison.OrdinalIgnoreCase)) view = PdfView(path, version);
                else if (QuickLookPictures.Contains(ext)) view = await PictureView(path);
                else if (QuickLookMedia.Contains(ext)) view = MediaView(path);
                else if (entry.Size is < 50_000_000 && await Task.Run(() => TextPreview.Read(path, QuickLookTextBytes)) is { } text) view = TextView(text);
                else if (await Thumbnails.GetThumbnailOnlyAsync(path, 1024, () => version == previewVersion) is { } thumb) view = ThumbnailView(thumb, vm);
            }
            if (version != previewVersion) return;
            view ??= await InfoView(vm);
            if (version != previewVersion) return;
            PreviewBody.Children.Clear();
            PreviewBody.Children.Add(view);
        }
    }

    /// <summary>A scroller that zooms with Ctrl+wheel, pinch and the zoom buttons.</summary>
    private ScrollViewer ZoomScroller(UIElement content)
    {
        var s = new ScrollViewer
        {
            Content = content, ZoomMode = ZoomMode.Enabled, MinZoomFactor = 0.25f, MaxZoomFactor = 6f,
            HorizontalScrollMode = ScrollMode.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        };
        previewScroller = s;
        PreviewZoomTools.Visibility = Visibility.Visible;
        return s;
    }

    /// <summary>Every page of a PDF, drawn by Windows' own renderer, one under the other; pages appear as they're drawn.</summary>
    private FrameworkElement PdfView(string path, int version)
    {
        var pages = new StackPanel { Spacing = 14, Padding = new Thickness(24), HorizontalAlignment = HorizontalAlignment.Center };
        var scroller = ZoomScroller(pages);
        // The card may not be laid out yet the first time it opens: then go by the window (the card fills it, less margins).
        double available = PreviewBody.ActualWidth > 0 ? PreviewBody.ActualWidth : Math.Min(1600, MainArea.ActualWidth - 56);
        double width = Math.Clamp(available - 64, 360, 900);
        _ = Render();
        return scroller;

        async Task Render()
        {
            try
            {
                var file = await Windows.Storage.StorageFile.GetFileFromPathAsync(path);
                var pdf = await Windows.Data.Pdf.PdfDocument.LoadFromFileAsync(file);
                if (version != previewVersion) return;
                uint count = pdf.PageCount;
                PreviewSubtitle.Text += count == 1 ? " · 1 page" : $" · {count} pages";
                double scale = Root.XamlRoot?.RasterizationScale ?? 1;
                for (uint i = 0; i < Math.Min(count, MaxPdfPages) && version == previewVersion; i++)
                {
                    using var page = pdf.GetPage(i);
                    // Twice the shown size, so text stays sharp when zoomed in.
                    uint pixels = (uint)Math.Min(2400, width * scale * 2);
                    var stream = new Windows.Storage.Streams.InMemoryRandomAccessStream();
                    await page.RenderToStreamAsync(stream, new Windows.Data.Pdf.PdfPageRenderOptions { DestinationWidth = pixels });
                    var image = new BitmapImage();
                    await image.SetSourceAsync(stream);
                    if (version != previewVersion) return;
                    pages.Children.Add(new Border
                    {
                        Background = new SolidColorBrush(Microsoft.UI.Colors.White), CornerRadius = new CornerRadius(4),
                        Child = new Image { Source = image, Width = width, Stretch = Stretch.Uniform },
                        Translation = new System.Numerics.Vector3(0, 0, 8), Shadow = new ThemeShadow(),
                    });
                }
                if (count > MaxPdfPages)
                    pages.Children.Add(new TextBlock { Text = $"Showing the first {MaxPdfPages} of {count} pages. Open the file to see the rest.", Foreground = Res("SecondaryText"), HorizontalAlignment = HorizontalAlignment.Center });
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or System.Runtime.InteropServices.COMException)
            {
                if (version != previewVersion) return;
                pages.Children.Add(new TextBlock { Text = "This PDF can't be shown here (it may be protected or damaged). Use Open to view it.", Foreground = Res("SecondaryText"), TextWrapping = TextWrapping.Wrap });
            }
        }
    }

    /// <summary>A picture at full resolution, fitted to the card; zoom in to see detail. Animated GIFs play.</summary>
    private async Task<FrameworkElement?> PictureView(string path)
    {
        var image = new BitmapImage();
        try
        {
            var file = await Windows.Storage.StorageFile.GetFileFromPathAsync(path);
            using var stream = await file.OpenReadAsync();
            await image.SetSourceAsync(stream);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or System.Runtime.InteropServices.COMException)
        {
            return null; // a format XAML can't decode (some HEIC, RAW): the thumbnail or icon will do
        }
        if (image.PixelWidth > 0) PreviewSubtitle.Text += $" · {image.PixelWidth} × {image.PixelHeight}";
        var view = new Image { Source = image, Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        var scroller = ZoomScroller(view);
        // Fitted: never larger than the card (or the picture itself); the zoom goes beyond that.
        void Fit()
        {
            double scale = Root.XamlRoot?.RasterizationScale ?? 1;
            view.MaxWidth = Math.Min(Math.Max(1, scroller.ViewportWidth - 32), image.PixelWidth / scale);
            view.MaxHeight = Math.Min(Math.Max(1, scroller.ViewportHeight - 32), image.PixelHeight / scale);
        }
        scroller.SizeChanged += (_, _) => Fit();
        return scroller;
    }

    private FrameworkElement MediaView(string path)
    {
        var player = new MediaPlayerElement
        {
            Source = Windows.Media.Core.MediaSource.CreateFromUri(new Uri(path)),
            AreTransportControlsEnabled = true, AutoPlay = true, Stretch = Stretch.Uniform, Margin = new Thickness(16),
        };
        quickLookPlayer = player;
        return player;
    }

    private FrameworkElement TextView(string text)
    {
        var scroller = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollMode = ScrollMode.Disabled };
        scroller.Content = new TextBlock
        {
            Text = text, FontFamily = new FontFamily("Cascadia Mono, Consolas"), FontSize = 13, TextWrapping = TextWrapping.Wrap,
            IsTextSelectionEnabled = true, Foreground = Res("PrimaryText"), Padding = new Thickness(28, 22, 28, 28), LineHeight = 20,
        };
        previewScroller = scroller;
        return scroller;
    }

    /// <summary>The shell's thumbnail (Office documents, models, fonts…), large, with the details under it.</summary>
    private FrameworkElement ThumbnailView(Binder.Core.Shell.IconImage thumb, RowVm vm)
    {
        var panel = new StackPanel { Spacing = 16, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Padding = new Thickness(24) };
        panel.Children.Add(new Image { Source = IconImages.ToImageSource(thumb), MaxWidth = 720, MaxHeight = 520, Stretch = Stretch.Uniform });
        panel.Children.Add(Details(vm));
        return panel;
    }

    /// <summary>A large icon and the details, for folders and anything Binder can't show.</summary>
    private async Task<FrameworkElement> InfoView(RowVm vm)
    {
        var icon = await icons.GetAsync(vm.Entry.Path, vm.Entry.IsFolder, 256);
        var panel = new StackPanel { Spacing = 18, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Padding = new Thickness(40) };
        panel.Children.Add(new Image { Source = IconImages.ToImageSource(icon), Width = 192, Height = 192 });
        panel.Children.Add(new TextBlock { Text = vm.Entry.Name, FontSize = 18, FontFamily = (FontFamily)Application.Current.Resources["UiFontSemiBold"], Foreground = Res("PrimaryText"), HorizontalAlignment = HorizontalAlignment.Center, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center });
        panel.Children.Add(Details(vm));
        return panel;
    }

    private static TextBlock Details(RowVm vm) => new()
    {
        Text = vm.Entry.IsFolder ? $"{vm.KindText}\nModified {vm.DateText}" : $"{vm.KindText} · {vm.SizeText}\nModified {vm.DateText}",
        TextAlignment = TextAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, Foreground = Res("SecondaryText"), TextWrapping = TextWrapping.Wrap,
    };
}
