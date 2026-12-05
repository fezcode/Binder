using Binder.Core.Operations;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace Binder.Operations;

/// <summary>Finder-styled dialogs: in the window's theme, rounded, Inter, accent primary action.</summary>
internal static class Dialogs
{
    private static Brush Res(string key) => (Brush)Application.Current.Resources[key];

    private static ContentDialog Base(XamlRoot root) => new()
    {
        XamlRoot = root,
        CornerRadius = new CornerRadius(14),
        Background = Res("PopupBackground"),
        BorderBrush = Res("PillBorder"),
        RequestedTheme = (root.Content as FrameworkElement)?.ActualTheme ?? ElementTheme.Dark,
    };

    private static Button ActionButton(string text, bool primary, bool danger = false) => new()
    {
        Content = text,
        MinWidth = 96,
        Height = 32,
        CornerRadius = new CornerRadius(16),
        Padding = new Thickness(16, 0, 16, 0),
        Background = danger ? new SolidColorBrush(Windows.UI.Color.FromArgb(255, 0xE5, 0x48, 0x4D))
                   : primary ? Res("AccentBrush") : Res("SecondaryButton"),
        Foreground = danger || primary ? Res("SelectedText") : Res("PrimaryText"),
    };

    /// <summary>"An item named … already exists". Null = the user cancelled the whole operation (Esc).</summary>
    public static async Task<(Resolution Choice, bool ApplyToAll)?> AskClashAsync(XamlRoot root, Clash clash)
    {
        var dialog = Base(root);
        (Resolution, bool)? answer = null;
        string name = Path.GetFileName(clash.Existing);
        string folder = Path.GetFileName(Path.GetDirectoryName(clash.Existing)?.TrimEnd('\\') ?? "") is { Length: > 0 } f ? f : Path.GetDirectoryName(clash.Existing) ?? "";
        var applyAll = new CheckBox { Content = "Apply to all", Foreground = Res("SecondaryText") };

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
        Button Add(string text, Resolution r, bool primary)
        {
            var b = ActionButton(text, primary);
            b.Click += (_, _) => { answer = (r, applyAll.IsChecked == true); dialog.Hide(); };
            buttons.Children.Add(b);
            return b;
        }
        Add("Skip", Resolution.Skip, false);
        // Replace is only offered when it is safe: never for a file against a folder, or two items of one paste.
        var keepBoth = Add("Keep Both", Resolution.KeepBoth, !clash.CanReplace);
        var main = clash.CanReplace
            ? Add(clash.BothFolders ? "Merge" : "Replace", clash.BothFolders ? Resolution.Merge : Resolution.Replace, true)
            : keepBoth;
        dialog.Opened += (_, _) => main.Focus(FocusState.Programmatic);

        dialog.Content = new StackPanel
        {
            Spacing = 14,
            MaxWidth = 440,
            Children =
            {
                new TextBlock { Text = $"An item named “{name}” already exists in “{folder}”.", FontSize = 15,
                                FontFamily = (FontFamily)Application.Current.Resources["UiFontSemiBold"], TextWrapping = TextWrapping.Wrap, Foreground = Res("PrimaryText") },
                new TextBlock { Text = !clash.CanReplace
                                    ? "One is a file and the other a folder (or both are part of this operation), so you can keep both or skip this item."
                                    : clash.BothFolders
                                    ? "Merge combines both folders; you'll be asked about any files with the same name."
                                    : "Replace it with the one you're moving, keep both, or skip this item.",
                                TextWrapping = TextWrapping.Wrap, Foreground = Res("SecondaryText"), FontSize = 13 },
                applyAll,
                buttons,
            },
        };
        await dialog.ShowAsync();
        return answer;
    }

    /// <summary>Shift+Delete confirmation. True = delete permanently.</summary>
    public static async Task<bool> ConfirmPermanentDeleteAsync(XamlRoot root, int count, string firstName, string? reason = null)
    {
        var dialog = Base(root);
        bool confirmed = false;
        var delete = ActionButton("Delete", primary: false, danger: true);
        var cancel = ActionButton("Cancel", primary: false);
        delete.Click += (_, _) => { confirmed = true; dialog.Hide(); };
        cancel.Click += (_, _) => dialog.Hide();
        string what = count == 1 ? $"“{firstName}”" : $"{count} items";
        dialog.Content = new StackPanel
        {
            Spacing = 14,
            MaxWidth = 420,
            Children =
            {
                new TextBlock { Text = $"Permanently delete {what}?", FontSize = 15, Foreground = Res("PrimaryText"),
                                FontFamily = (FontFamily)Application.Current.Resources["UiFontSemiBold"], TextWrapping = TextWrapping.Wrap },
                new TextBlock { Text = (reason is null ? "" : reason + " ") + "You can't undo this action.", Foreground = Res("SecondaryText"),
                                FontSize = 13, TextWrapping = TextWrapping.Wrap },
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Children = { cancel, delete } },
            },
        };
        dialog.Opened += (_, _) => cancel.Focus(FocusState.Programmatic); // Enter must not delete by accident
        await dialog.ShowAsync();
        return confirmed;
    }
}
