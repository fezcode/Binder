using System.Globalization;
using Binder.Core.Formatting;
using Binder.Core.Places;
using Binder.Core.Polish;
using Binder.Imaging;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;

namespace Binder;

/// <summary>
/// The preview pane (Explorer's preview/details pane, Finder's Preview): pictures, the first page of PDFs,
/// playable audio and video, the start of text files, otherwise a thumbnail; then the item's details.
/// Online-only cloud files only ever get their thumbnail (reading them would download them).
/// </summary>
public sealed partial class MainWindow
{
    private static readonly HashSet<string> PictureTypes = new(StringComparer.OrdinalIgnoreCase) { ".jpg", ".jpeg", ".png", ".gif", ".bmp", ".webp", ".tif", ".tiff", ".ico", ".heic" };
    private static readonly HashSet<string> MediaTypes = new(StringComparer.OrdinalIgnoreCase) { ".mp4", ".m4v", ".mov", ".wmv", ".avi", ".mkv", ".webm", ".mp3", ".m4a", ".wav", ".wma", ".flac", ".aac", ".ogg" };

    private Microsoft.UI.Dispatching.DispatcherQueueTimer? previewPaneTimer;
    private int previewPaneVersion;
    private MediaPlayerElement? previewPlayer;

    private void ConfigurePreviewPane()
    {
        PreviewPaneHost.Width = Math.Clamp(settings.PreviewPaneWidth, 220, 600);
        double start = 0;
        PreviewPaneSplitter.DragStarted += () => start = PreviewPaneHost.ActualWidth;
        PreviewPaneSplitter.Dragged += dx => PreviewPaneHost.Width = Math.Clamp(start - dx, 220, 600);
        PreviewPaneSplitter.DragCompleted += () => { settings.PreviewPaneWidth = PreviewPaneHost.Width; SaveSettings(); };
        PreviewPaneHost.Visibility = settings.ShowPreviewPane ? Visibility.Visible : Visibility.Collapsed;
        Closed += (_, _) => StopPreviewPlayer();
    }

    private void ShowPreviewPaneClick(object sender, RoutedEventArgs e) => SetPreviewPane(ShowPreviewItem.IsChecked);

    internal void SetPreviewPane(bool show)
    {
        settings.ShowPreviewPane = show;
        SaveSettings();
        ShowPreviewItem.IsChecked = show;
        PreviewPaneHost.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        if (show) _ = UpdatePreviewPaneAsync(); else { StopPreviewPlayer(); PreviewPanePanel.Children.Clear(); }
    }

    /// <summary>Selection changes come in bursts (Ctrl+A, arrow keys held down): show the last one.</summary>
    private void SchedulePreviewPane()
    {
        if (!settings.ShowPreviewPane) return;
        previewPaneTimer ??= CreatePreviewTimer();
        previewPaneTimer.Stop();
        previewPaneTimer.Start();
    }

    private Microsoft.UI.Dispatching.DispatcherQueueTimer CreatePreviewTimer()
    {
        var timer = DispatcherQueue.CreateTimer();
        timer.Interval = TimeSpan.FromMilliseconds(120);
        timer.IsRepeating = false;
        timer.Tick += (_, _) => _ = UpdatePreviewPaneAsync();
        return timer;
    }

    /// <summary>
    /// Releases the player and its source completely: until they're disposed the file can stay open, and renaming,
    /// moving or deleting the file just previewed would fail as "in use".
    /// </summary>
    private void StopPreviewPlayer()
    {
        if (previewPlayer is { } element)
        {
            var player = element.MediaPlayer;
            player?.Pause();
            element.Source = null;
            element.SetMediaPlayer(null);
            player?.Dispose();
        }
        previewSource?.Dispose();
        previewSource = null;
        previewPlayer = null;
    }

    private Windows.Media.Core.MediaSource? previewSource;

    private async Task UpdatePreviewPaneAsync()
    {
        if (!settings.ShowPreviewPane) return;
        int version = ++previewPaneVersion;
        bool Stale() => version != previewPaneVersion;
        StopPreviewPlayer();
        var panel = PreviewPanePanel;
        panel.Children.Clear();

        var selected = ActiveList.SelectedItems.OfType<RowVm>().Where(r => !r.IsNote).ToList();
        if (selected.Count > 1)
        {
            long bytes = selected.Where(r => !r.Entry.IsFolder).Sum(r => r.Entry.Size ?? 0);
            panel.Children.Add(PaneTitle($"{selected.Count} items"));
            panel.Children.Add(PaneDetail(SizeFormatter.FreeSpace(bytes, CultureInfo.CurrentCulture) + " in files"));
            return;
        }
        if (selected.Count == 0)
        {
            if (tree.Folder is { } folder)
            {
                panel.Children.Add(PaneTitle(Location.Title(folder)));
                panel.Children.Add(PaneDetail($"{rows.Count(r => !r.IsNote)} items"));
            }
            return;
        }

        var vm = selected[0];
        string path = vm.Entry.Path;
        string ext = Path.GetExtension(path);
        bool real = Location.KindOf(path) == LocationKind.Folder && !vm.Entry.IsFolder;
        bool online = real && await Task.Run(() => CloudFiles.IsOnlineOnly(path));
        if (Stale()) return;

        FrameworkElement? view = null;
        if (real && !online)
        {
            if (PictureTypes.Contains(ext)) view = Picture(new BitmapImage(new Uri(path)) { DecodePixelWidth = 600 });
            else if (ext.Equals(".pdf", StringComparison.OrdinalIgnoreCase)) view = await PdfPageAsync(path);
            else if (MediaTypes.Contains(ext)) view = Player(path);
            else if (await Task.Run(() => TextPreview.Read(path)) is { } text)
                view = new Border
                {
                    CornerRadius = new CornerRadius(8), Padding = new Thickness(10), MaxHeight = 320,
                    Background = (Brush)Application.Current.Resources["CardBackground"],
                    Child = new TextBlock
                    {
                        Text = text.Length > 4000 ? text[..4000] : text, FontSize = 11, TextWrapping = TextWrapping.Wrap,
                        FontFamily = new FontFamily("Cascadia Mono, Consolas"), IsTextSelectionEnabled = true,
                    },
                };
            if (Stale()) return;
        }
        if (view is null)
        {
            var img = await Thumbnails.GetAsync(path, 256) ?? await icons.GetAsync(path, vm.Entry.IsFolder, 48);
            if (Stale()) return;
            view = Picture(IconImages.ToImageSource(img));
        }
        panel.Children.Add(view);
        panel.Children.Add(PaneTitle(vm.Entry.Name));
        panel.Children.Add(PaneDetail(vm.KindText));
        AddPreviewDetails(panel, vm);
    }

    /// <summary>Size and dates under the preview (and more once the item's properties are read).</summary>
    partial void AddPreviewDetailsExtra(StackPanel panel, RowVm vm);

    private void AddPreviewDetails(StackPanel panel, RowVm vm)
    {
        var grid = new Grid { ColumnSpacing = 10, RowSpacing = 4, Margin = new Thickness(0, 6, 0, 0) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        void Row(string label, string? value)
        {
            if (string.IsNullOrEmpty(value)) return;
            int r = grid.RowDefinitions.Count;
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var l = PaneDetail(label); Grid.SetRow(l, r);
            var v = new TextBlock { Text = value, FontSize = 12, TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true };
            Grid.SetRow(v, r); Grid.SetColumn(v, 1);
            grid.Children.Add(l); grid.Children.Add(v);
        }
        if (!vm.Entry.IsFolder) Row("Size", vm.SizeText);
        Row("Created", vm.CreatedText);
        Row("Modified", vm.DateText);
        Row("Where", Path.GetDirectoryName(vm.Entry.Path.TrimEnd('\\')));
        panel.Children.Add(grid);
        AddPreviewDetailsExtra(panel, vm);
    }

    private static Image Picture(ImageSource? source) =>
        new() { Source = source, MaxHeight = 260, Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Center };

    private static TextBlock PaneTitle(string text) => new()
    {
        Text = text, FontSize = 15, TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true,
        FontFamily = (FontFamily)Application.Current.Resources["UiFontSemiBold"],
    };

    private static TextBlock PaneDetail(string text) => new()
    {
        Text = text, FontSize = 12, TextWrapping = TextWrapping.Wrap,
        Foreground = (Brush)Application.Current.Resources["SecondaryText"],
    };

    private MediaPlayerElement Player(string path)
    {
        previewSource = Windows.Media.Core.MediaSource.CreateFromUri(new Uri(path));
        var player = new MediaPlayerElement
        {
            Source = previewSource,
            AreTransportControlsEnabled = true,
            AutoPlay = false,
            MaxHeight = 220,
            Stretch = Stretch.Uniform,
        };
        player.TransportControls.IsCompact = true;
        previewPlayer = player;
        return player;
    }

    /// <summary>The first page of a PDF, drawn by Windows' own PDF renderer.</summary>
    private static async Task<FrameworkElement?> PdfPageAsync(string path)
    {
        try
        {
            var file = await Windows.Storage.StorageFile.GetFileFromPathAsync(path);
            var pdf = await Windows.Data.Pdf.PdfDocument.LoadFromFileAsync(file);
            if (pdf.PageCount == 0) return null;
            using var page = pdf.GetPage(0);
            var stream = new Windows.Storage.Streams.InMemoryRandomAccessStream();
            await page.RenderToStreamAsync(stream, new Windows.Data.Pdf.PdfPageRenderOptions { DestinationWidth = 560 });
            var image = new BitmapImage();
            await image.SetSourceAsync(stream);
            var view = Picture(image);
            view.MaxHeight = 360;
            return new StackPanel { Spacing = 4, Children = { view, PaneDetail(pdf.PageCount == 1 ? "1 page" : $"{pdf.PageCount} pages") } };
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or System.Runtime.InteropServices.COMException)
        {
            return null; // password-protected or damaged: the thumbnail will do
        }
    }
}
