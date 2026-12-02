using Binder.Core.Places;
using Binder.Core.Polish;
using Binder.Imaging;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Input;
using Windows.System;

namespace Binder;

/// <summary>Quick Look: Space shows the selected item; arrows move; Space or Esc closes.</summary>
public sealed partial class MainWindow
{
    private static readonly HashSet<string> ImageTypes = new(StringComparer.OrdinalIgnoreCase)
        { ".png", ".jpg", ".jpeg", ".gif", ".bmp", ".webp", ".tif", ".tiff", ".heic", ".ico", ".mp4", ".mov", ".mkv", ".avi", ".pdf" };
    private int previewVersion;

    private bool PreviewOpen => PreviewOverlay.Visibility == Visibility.Visible;

    private void TogglePreview()
    {
        if (PreviewOpen) { ClosePreview(); return; }
        if (ActiveList.SelectedItem is not RowVm { IsNote: false } vm) return;
        PreviewOverlay.Visibility = Visibility.Visible;
        ShowPreview(vm);
    }

    private void ClosePreview()
    {
        PreviewOverlay.Visibility = Visibility.Collapsed;
        previewVersion++;
        ActiveList.Focus(FocusState.Programmatic);
    }

    private void PreviewOverlayTapped(object sender, TappedRoutedEventArgs e) => ClosePreview();
    private void PreviewCardTapped(object sender, TappedRoutedEventArgs e) => e.Handled = true; // clicks on the card don't close it

    /// <summary>While the preview is open: arrows move the selection, Space/Esc close. Returns true if handled.</summary>
    private bool PreviewKey(VirtualKey key)
    {
        if (!PreviewOpen) return false;
        switch (key)
        {
            case VirtualKey.Space or VirtualKey.Escape:
                ClosePreview();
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

    private void ShowPreview(RowVm vm)
    {
        int version = ++previewVersion;
        var entry = vm.Entry;
        PreviewTitle.Text = entry.Name;
        PreviewSmallIcon.Source = vm.Icon;
        PreviewImage.Source = null;
        PreviewImage.Visibility = PreviewTextHost.Visibility = PreviewInfo.Visibility = Visibility.Collapsed;
        bool inZip = Location.KindOf(entry.Path) == LocationKind.Zip;
        string ext = Path.GetExtension(entry.Name);
        _ = Load();

        async Task Load()
        {
            if (!entry.IsFolder && !inZip && ImageTypes.Contains(ext) && await Thumbnails.GetAsync(entry.Path, 1024) is { } thumb)
            {
                if (version != previewVersion) return;
                PreviewImage.Source = IconImages.ToImageSource(thumb);
                PreviewImage.Visibility = Visibility.Visible;
                return;
            }
            if (!entry.IsFolder && !inZip && entry.Size is < 50_000_000 && await Task.Run(() => TextPreview.Read(entry.Path)) is { } text)
            {
                if (version != previewVersion) return;
                PreviewText.Text = text;
                PreviewTextHost.Visibility = Visibility.Visible;
                return;
            }
            var icon = await icons.GetAsync(entry.Path, entry.IsFolder, 256);
            if (version != previewVersion) return;
            PreviewBigIcon.Source = IconImages.ToImageSource(icon);
            PreviewDetails.Text = $"{vm.KindText}\n{vm.SizeText}\nModified {vm.DateText}";
            PreviewInfo.Visibility = Visibility.Visible;
        }
    }
}
