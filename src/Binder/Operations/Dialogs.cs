using Binder.Core.Operations;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace Binder.Operations;

/// <summary>One Binder modal: built by <see cref="Dialogs.Create"/>, shown with <see cref="ShowAsync"/>.</summary>
internal sealed class Modal
{
    public required ContentDialog Dialog { get; init; }
    /// <summary>The main action's button; null for a modal that can only be closed.</summary>
    public Button? Accept { get; init; }
    internal bool Accepted;
    public bool CanAccept { set { if (Accept is not null) Accept.IsEnabled = value; } }
    /// <returns>True when the main action was chosen; false for Cancel, Esc or a click-away.</returns>
    public async Task<bool> ShowAsync() { await Dialogs.ShowAsync(Dialog); return Accepted; }
}

/// <summary>
/// Binder's modals: one look for all of them (icon badge, title, message, pill buttons; in the window's theme), and
/// one place that knows a modal is open, so the window behind it ignores its keys (<see cref="IsOpen"/>).
/// </summary>
internal static class Dialogs
{
    private static readonly List<ContentDialog> Open = [];

    /// <summary>True while a modal is shown over this window: the window's own shortcuts must not run.</summary>
    public static bool IsOpen(XamlRoot? root) => root is not null && Open.Any(d => d.XamlRoot == root);

    /// <summary>Shows a dialog as this window's modal. A window shows one at a time: a second one waits its turn
    /// (WinUI throws otherwise).</summary>
    public static async Task ShowAsync(ContentDialog dialog)
    {
        while (IsOpen(dialog.XamlRoot)) await Task.Delay(100);
        Open.Add(dialog);
        try { await dialog.ShowAsync(); }
        finally { Open.Remove(dialog); }
    }

    private static Brush Res(string key) => (Brush)Application.Current.Resources[key];
    private static FontFamily Font(string key) => (FontFamily)Application.Current.Resources[key];

    private static ContentDialog Base(XamlRoot root)
    {
        var dialog = new ContentDialog
        {
            XamlRoot = root,
            CornerRadius = new CornerRadius(14),
            Background = Res("PopupBackground"),
            BorderBrush = Res("PopupBorder"),
            RequestedTheme = (root.Content as FrameworkElement)?.ActualTheme ?? ElementTheme.Dark,
        };
        // Binder draws its own buttons: the stock button strip would leave an empty band under them.
        dialog.Opened += (_, _) => { if (Find(dialog, "CommandSpace") is { } strip) strip.Visibility = Visibility.Collapsed; };
        return dialog;
    }

    private static FrameworkElement? Find(DependencyObject parent, string name)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is FrameworkElement f && f.Name == name) return f;
            if (Find(child, name) is { } found) return found;
        }
        return null;
    }

    private static Button ActionButton(string text, bool primary, bool danger = false) => new()
    {
        Content = text,
        MinWidth = 104,
        Height = 32,
        CornerRadius = new CornerRadius(16),
        Padding = new Thickness(18, 0, 18, 0),
        FontFamily = Font("UiFontSemiBold"),
        FontSize = 13,
        Background = danger ? Res("DangerBrush") : primary ? Res("AccentBrush") : Res("SecondaryButton"),
        Foreground = danger || primary ? Res("SelectedText") : Res("PrimaryText"),
    };

    /// <summary>The round icon beside a modal's title: red for something that can't be undone.</summary>
    private static Border Badge(string glyph, bool danger) => new()
    {
        Width = 40, Height = 40, CornerRadius = new CornerRadius(20), VerticalAlignment = VerticalAlignment.Top,
        Background = danger ? Res("DangerBrush") : Res("SecondaryButton"),
        Child = new FontIcon { Glyph = glyph, FontSize = 17, Foreground = danger ? Res("SelectedText") : Res("AccentBrush") },
    };

    private static Grid Layout(string title, string? message, UIElement? body, string glyph, bool danger, UIElement buttons, double width)
    {
        var text = new StackPanel { Spacing = 5, VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(new TextBlock { Text = title, FontSize = 16, FontFamily = Font("UiFontSemiBold"), TextWrapping = TextWrapping.Wrap, Foreground = Res("PrimaryText") });
        if (!string.IsNullOrEmpty(message))
            text.Children.Add(new TextBlock { Text = message, FontSize = 13, TextWrapping = TextWrapping.Wrap, Foreground = Res("SecondaryText") });
        var grid = new Grid { Width = width, ColumnSpacing = 14, RowSpacing = 18 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        for (int i = 0; i < 3; i++) grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var badge = Badge(glyph, danger);
        Grid.SetColumn(text, 1);
        grid.Children.Add(badge);
        grid.Children.Add(text);
        if (body is FrameworkElement b) { Grid.SetRow(b, 1); Grid.SetColumnSpan(b, 2); grid.Children.Add(b); }
        if (buttons is FrameworkElement row) { Grid.SetRow(row, 2); Grid.SetColumnSpan(row, 2); grid.Children.Add(row); }
        return grid;
    }

    /// <summary>
    /// A Binder modal. <paramref name="accept"/> null = nothing to confirm (only the close button, shown as the main
    /// one). Enter runs the main action from a text box; a <paramref name="danger"/> modal starts on Cancel, so Enter
    /// can't destroy anything by accident. <paramref name="focus"/> takes the keyboard instead when given.
    /// </summary>
    public static Modal Create(XamlRoot root, string title, string? message = null, UIElement? body = null, string glyph = "\uE946",
        bool danger = false, string? accept = "OK", string cancel = "Cancel", Control? focus = null, double width = 400)
    {
        var dialog = Base(root);
        Button? acceptButton = accept is null ? null : ActionButton(accept, primary: true, danger);
        var cancelButton = ActionButton(cancel, primary: accept is null);
        var modal = new Modal { Dialog = dialog, Accept = acceptButton };
        cancelButton.Click += (_, _) => dialog.Hide();
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Children = { cancelButton } };
        if (acceptButton is not null)
        {
            acceptButton.Click += (_, _) => { modal.Accepted = true; dialog.Hide(); };
            buttons.Children.Add(acceptButton);
        }
        var layout = Layout(title, message, body, glyph, danger, buttons, width);
        layout.KeyDown += (_, e) =>
        {
            if (e.Key != Windows.System.VirtualKey.Enter || acceptButton is not { IsEnabled: true }) return;
            if (Microsoft.UI.Xaml.Input.FocusManager.GetFocusedElement(root) is not TextBox { AcceptsReturn: false }) return;
            e.Handled = true;
            modal.Accepted = true;
            dialog.Hide();
        };
        dialog.Content = layout;
        dialog.Opened += (_, _) =>
        {
            Control first = focus ?? (danger || acceptButton is null ? cancelButton : acceptButton);
            first.Focus(FocusState.Programmatic);
            if (first is TextBox box) box.SelectAll();
        };
        return modal;
    }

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

        var footer = new Grid();
        footer.Children.Add(applyAll);
        footer.Children.Add(buttons);
        dialog.Content = Layout($"An item named “{name}” already exists in “{folder}”.",
            !clash.CanReplace
                ? "One is a file and the other a folder (or both are part of this operation), so you can keep both or skip this item."
                : clash.BothFolders
                ? "Merge combines both folders; you'll be asked about any files with the same name."
                : "Replace it with the one you're moving, keep both, or skip this item.",
            null, "\uE8C8", danger: false, footer, 480);
        await ShowAsync(dialog);
        return answer;
    }

    /// <summary>Shift+Delete confirmation. True = delete permanently.</summary>
    public static Task<bool> ConfirmPermanentDeleteAsync(XamlRoot root, int count, string firstName, string? reason = null)
    {
        string what = count == 1 ? $"“{firstName}”" : $"{count} items";
        return Create(root, $"Permanently delete {what}?", (reason is null ? "" : reason + " ") + "You can't undo this action.",
            glyph: "\uE74D", danger: true, accept: "Delete").ShowAsync();
    }
}
