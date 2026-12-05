using Binder.Core.Places;
using Binder.Core.Polish;
using Binder.Core.Shell;
using Binder.Imaging;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace Binder;

/// <summary>
/// Get Info (Ctrl+I, item menu): Finder's info window — everything about one item, with an editable comment,
/// Locked (read-only) and Hidden switches, and the app that opens it.
/// </summary>
public sealed partial class MainWindow
{
    private bool infoOpen;

    /// <summary>Dimensions, length and authors under the preview pane's details (read off the UI thread).</summary>
    partial void AddPreviewDetailsExtra(StackPanel panel, RowVm vm)
    {
        if (vm.Entry.IsFolder || Location.KindOf(vm.Entry.Path) != LocationKind.Folder) return;
        int version = previewPaneVersion;
        _ = Load();
        async Task Load()
        {
            // Online-only files: their property handler could download them, so nothing is read.
            var info = await Task.Run(() => CloudFiles.IsOnlineOnly(vm.Entry.Path) ? null : ShellProperties.Read(vm.Entry.Path));
            if (version != previewPaneVersion || info is null) return;
            foreach (var (label, value) in MediaRows(info))
                panel.Children.Add(new TextBlock { Text = $"{label}: {value}", FontSize = 12, TextWrapping = TextWrapping.Wrap, Foreground = (Brush)Application.Current.Resources["SecondaryText"] });
            if (!string.IsNullOrWhiteSpace(info.Comment))
                panel.Children.Add(new TextBlock { Text = info.Comment, FontSize = 12, FontStyle = Windows.UI.Text.FontStyle.Italic, TextWrapping = TextWrapping.Wrap });
        }
    }

    private static readonly SemaphoreSlim MediaSlots = new(4, 4);

    /// <summary>Dimensions / Length / Authors columns: read each shown file's properties once, a few at a time.</summary>
    private static void LoadMedia(RowVm vm)
    {
        if (vm.MediaRequested || vm.IsNote || vm.Entry.IsFolder || Location.KindOf(vm.Entry.Path) != LocationKind.Folder) return;
        vm.MediaRequested = true;
        string path = vm.Entry.Path;
        _ = Load();
        async Task Load()
        {
            await MediaSlots.WaitAsync();
            MediaInfo info;
            try { info = await Task.Run(() => CloudFiles.IsOnlineOnly(path) ? new MediaInfo(null, null, null, null) : ShellProperties.Read(path)); }
            finally { MediaSlots.Release(); }
            vm.SetMedia(info.Dimensions, info.Duration, info.Authors, info.Comment);
        }
    }

    /// <summary>Owner column: read each shown item's owner once (from its security descriptor), a few at a time.</summary>
    private static void LoadOwner(RowVm vm)
    {
        if (vm.OwnerRequested || vm.IsNote || Location.KindOf(vm.Entry.Path) != LocationKind.Folder) return;
        vm.OwnerRequested = true;
        string path = vm.Entry.Path;
        _ = Load();
        async Task Load()
        {
            await MediaSlots.WaitAsync();
            try { vm.OwnerText = await Task.Run(() => FileOwner.Of(path)) ?? ""; }
            finally { MediaSlots.Release(); }
        }
    }

    private static IEnumerable<(string Label, string Value)> MediaRows(MediaInfo info)
    {
        if (info.Dimensions is { } d) yield return ("Dimensions", d);
        if (info.Duration is { } t) yield return ("Length", t.TotalHours >= 1 ? t.ToString(@"h\:mm\:ss") : t.ToString(@"m\:ss"));
        if (info.Authors is { } a) yield return ("Authors", a);
    }

    private void GetInfoSelection()
    {
        if (rows.Where(r => r.IsSelected && !r.IsNote).ToList() is [var one]) _ = ShowGetInfoAsync(one);
    }

    internal async Task ShowGetInfoAsync(RowVm vm)
    {
        if (infoOpen) return;
        infoOpen = true;
        try
        {
            string path = vm.Entry.Path;
            bool real = Location.KindOf(path) == LocationKind.Folder && Path.Exists(path);
            var panel = new StackPanel { Spacing = 10, MinWidth = 380 };
            var image = new Image { Width = 96, Height = 96, Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Left };
            panel.Children.Add(new StackPanel
            {
                Orientation = Orientation.Horizontal, Spacing = 14,
                Children =
                {
                    image,
                    new StackPanel
                    {
                        VerticalAlignment = VerticalAlignment.Center, Spacing = 2,
                        Children = { PaneTitle(vm.Entry.Name), PaneDetail($"{vm.KindText} — {(vm.Entry.IsFolder ? (vm.FolderSize is { } s ? Binder.Core.Formatting.SizeFormatter.Item(s, false, System.Globalization.CultureInfo.CurrentCulture) : "folder") : vm.SizeText)}") },
                    },
                },
            });

            var info = real ? await Task.Run(() => CloudFiles.IsOnlineOnly(path) ? new MediaInfo(null, null, null, null) : ShellProperties.Read(path)) : new MediaInfo(null, null, null, null);
            var details = new List<(string, string?)>
            {
                ("Where", Path.GetDirectoryName(path.TrimEnd('\\'))),
                ("Created", vm.CreatedText),
                ("Modified", vm.DateText),
            };
            details.AddRange(MediaRows(info).Select(r => (r.Label, (string?)r.Value)));
            if (vm.TagList.Count > 0) details.Add(("Tags", string.Join(", ", vm.TagList)));
            if (!vm.Entry.IsFolder && real && Launcher.DefaultAppName(path) is { } app) details.Add(("Opens with", app));
            var grid = new Grid { ColumnSpacing = 12, RowSpacing = 4 };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            foreach (var (label, value) in details.Where(d => !string.IsNullOrEmpty(d.Item2)))
            {
                int r = grid.RowDefinitions.Count;
                grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                var l = PaneDetail(label); Grid.SetRow(l, r);
                var v = new TextBlock { Text = value, FontSize = 12, TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true };
                Grid.SetRow(v, r); Grid.SetColumn(v, 1);
                grid.Children.Add(l); grid.Children.Add(v);
            }
            panel.Children.Add(grid);

            TextBox? comment = null;
            ToggleSwitch? locked = null, hidden = null;
            if (real)
            {
                if (!vm.Entry.IsFolder)
                {
                    comment = new TextBox { Header = "Comments", Text = info.Comment ?? "", AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 60 };
                    panel.Children.Add(comment);
                    var change = new HyperlinkButton { Content = "Change the app that opens it…", Padding = new Thickness(0) };
                    change.Click += (_, _) => { if (Launcher.OpenWith(path) is { } error) ShowBanner(error); };
                    panel.Children.Add(change);
                }
                var attributes = File.GetAttributes(path);
                locked = new ToggleSwitch { Header = "Locked (read-only)", IsOn = attributes.HasFlag(FileAttributes.ReadOnly) && !vm.Entry.IsFolder, IsEnabled = !vm.Entry.IsFolder };
                hidden = new ToggleSwitch { Header = "Hidden", IsOn = attributes.HasFlag(FileAttributes.Hidden) };
                panel.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 24, Children = { locked, hidden } });
            }

            var dialog = new ContentDialog
            {
                XamlRoot = Root.XamlRoot,
                Title = "Info",
                Content = new ScrollViewer { Content = panel, MaxHeight = 560 },
                PrimaryButtonText = real ? "Save" : null,
                CloseButtonText = real ? "Cancel" : "Done",
                DefaultButton = ContentDialogButton.Primary,
                RequestedTheme = Root.ActualTheme,
            };
            _ = LoadImage();
            async Task LoadImage()
            {
                var img = await Thumbnails.GetAsync(path, 192) ?? await icons.GetAsync(path, vm.Entry.IsFolder, 48);
                image.Source = IconImages.ToImageSource(img);
            }
            if (await dialog.ShowAsync() != ContentDialogResult.Primary || !real) return;

            if (comment is not null && comment.Text != (info.Comment ?? "") && !await Task.Run(() => ShellProperties.WriteComment(path, comment.Text)))
                ShowBanner("This kind of file can't hold a comment.");
            try
            {
                var attributes = File.GetAttributes(path);
                var updated = attributes;
                if (locked is { IsEnabled: true }) updated = locked.IsOn ? updated | FileAttributes.ReadOnly : updated & ~FileAttributes.ReadOnly;
                if (hidden is not null) updated = hidden.IsOn ? updated | FileAttributes.Hidden : updated & ~FileAttributes.Hidden;
                if (updated != attributes) File.SetAttributes(path, updated);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                ShowBanner($"Couldn't change “{vm.Entry.Name}”: {e.Message}");
            }
            _ = RefreshAsync();
        }
        finally { infoOpen = false; }
    }
}
