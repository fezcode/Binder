using System.Runtime.InteropServices;
using Binder.Core.Operations;
using Binder.Core.Settings;
using Microsoft.UI.Input;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Graphics;
using WinRT.Interop;

namespace Binder.Operations;

/// <summary>
/// One Binder modal: a small window of its own, owned by the Binder window it belongs to (always above it, and that
/// window takes no input until this one is answered). It can be dragged anywhere by its top strip or its title, and
/// carries the window buttons the user chose (only close does anything). Built by <see cref="Dialogs.Create"/>.
/// </summary>
internal sealed class Modal
{
    private readonly TaskCompletionSource done = new();
    private readonly Window window = new();
    private readonly Window? owner;
    private readonly XamlRoot ownerRoot;
    private readonly Grid root;
    private readonly FrameworkElement strip, header, buttons;
    private readonly StackPanel content, column;
    private readonly double width;
    private InputNonClientPointerSource? nonClient;
    private bool shown, closed;
    private ForwardClicks? forward;

    /// <summary>The main action's button; null for a modal that can only be closed.</summary>
    public Button? Accept { get; init; }
    /// <summary>What takes the keyboard when the modal opens.</summary>
    public Control? First { get; set; }
    public bool Accepted { get; private set; }
    /// <summary>The window's title (taskbar, Alt+Tab): "title - Binder".</summary>
    public string? Title { get; init; }
    /// <summary>False: a window beside its Binder window, not over it (the operation details). That window keeps
    /// taking input, and other modals don't wait for this one.</summary>
    public bool Blocking { get; init; } = true;
    public bool IsClosed => closed;
    public bool CanAccept { set { if (Accept is not null) Accept.IsEnabled = value; } }
    internal XamlRoot OwnerRoot => ownerRoot;
    /// <summary>The modal's own window, for pickers it opens (its Binder window is disabled meanwhile).</summary>
    internal nint Handle => WinRT.Interop.WindowNative.GetWindowHandle(window);

    internal Modal(XamlRoot ownerRoot, FrameworkElement header, UIElement? body, UIElement footer, double width)
    {
        this.ownerRoot = ownerRoot;
        this.header = header;
        this.width = width;
        owner = App.Current.WindowFor(ownerRoot);
        var settings = App.Settings;
        var res = Application.Current.Resources;

        // The top strip: the user's window buttons at their side; the rest of it drags the window.
        bool windowsStyle = settings.WindowButtons == WindowButtonsPosition.Windows;
        bool right = windowsStyle || settings.WindowButtons == WindowButtonsPosition.Right;
        if (windowsStyle)
        {
            var caption = new Controls.CaptionButtons { CloseOnly = true, HorizontalAlignment = HorizontalAlignment.Right };
            caption.CloseRequested += (_, _) => Close(false);
            buttons = caption;
        }
        else
        {
            var lights = new Controls.WindowButtons
            {
                CloseOnly = true, Mirrored = right, VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = right ? HorizontalAlignment.Right : HorizontalAlignment.Left,
                Margin = new Thickness(14, 0, 14, 0),
            };
            lights.CloseRequested += (_, _) => Close(false);
            buttons = lights;
        }
        strip = new Grid { Height = 34, Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent), Children = { buttons } };

        content = new StackPanel { Spacing = 18, Padding = new Thickness(22, 6, 22, 22), Children = { header } };
        if (body is not null) content.Children.Add(body);
        content.Children.Add(footer);
        column = new StackPanel { VerticalAlignment = VerticalAlignment.Top, Children = { strip, content } };
        root = new Grid
        {
            Background = (Brush)res["PopupBackground"],
            RequestedTheme = (ownerRoot.Content as FrameworkElement)?.ActualTheme ?? ElementTheme.Dark,
            Children = { column },
        };
        root.KeyDown += (_, e) =>
        {
            if (e.Key == Windows.System.VirtualKey.Escape) { e.Handled = true; Close(false); }
            // Enter in a text box is the main action (a focused button answers Enter itself).
            else if (e.Key == Windows.System.VirtualKey.Enter && Accept is { IsEnabled: true }
                     && Microsoft.UI.Xaml.Input.FocusManager.GetFocusedElement(root.XamlRoot) is TextBox { AcceptsReturn: false } or PasswordBox)
            { e.Handled = true; Close(true); }
        };
        column.SizeChanged += (_, _) => { if (shown) Fit(); UpdateRegions(); };
        root.SizeChanged += (_, _) => { if (shown) Fit(); };
        root.Loaded += (_, _) =>
        {
            Fit();
            UpdateRegions();
            if (First is { } first)
            {
                first.Focus(FocusState.Programmatic);
                if (first is TextBox box) box.SelectAll();
            }
        };
        window.Content = root;
        window.Closed += (_, _) => Finished();
    }

    private double Scale => ownerRoot.RasterizationScale;

    /// <summary>
    /// The window is exactly as big as its content, whatever that turns out to be (a preview list growing, say).
    /// The frame Windows adds around the content differs by window style, so it is measured, not assumed: the
    /// outer size changes by what the content area is off by.
    /// </summary>
    private void Fit()
    {
        if (closed || root.ActualWidth <= 0 || column.ActualHeight <= 0) return;
        int dx = (int)Math.Round((width - root.ActualWidth) * Scale), dy = (int)Math.Round((column.ActualHeight - root.ActualHeight) * Scale);
        if (Math.Abs(dx) <= 1 && Math.Abs(dy) <= 1) return;
        var outer = window.AppWindow.Size;
        window.AppWindow.Resize(new SizeInt32(outer.Width + dx, outer.Height + dy));
    }

    private void UpdateRegions()
    {
        if (nonClient is null || root.XamlRoot is null || closed) return;
        try
        {
            nonClient.SetRegionRects(NonClientRegionKind.Caption, [ToPixels(strip), ToPixels(header)]);
            nonClient.SetRegionRects(NonClientRegionKind.Passthrough, [ToPixels(buttons)]);
        }
        catch (ObjectDisposedException) { nonClient = null; } // closing
    }

    private RectInt32 ToPixels(FrameworkElement e)
    {
        double scale = root.XamlRoot?.RasterizationScale ?? 1;
        var b = e.TransformToVisual(root).TransformBounds(new Windows.Foundation.Rect(0, 0, e.ActualWidth, e.ActualHeight));
        return new RectInt32((int)Math.Round(b.X * scale), (int)Math.Round(b.Y * scale), (int)Math.Round(b.Width * scale), (int)Math.Round(b.Height * scale));
    }

    /// <returns>True when the main action was chosen; false for Cancel, Esc or the close button.</returns>
    public async Task<bool> ShowAsync()
    {
        if (Blocking) await Dialogs.Enter(this);
        try
        {
            if (closed) return Accepted; // answered for it while it waited its turn (a stall warning whose operation moved on)
            nint hwnd = WindowNative.GetWindowHandle(window);
            nint ownerHwnd = owner is null ? 0 : WindowNative.GetWindowHandle(owner);
            var presenter = OverlappedPresenter.Create();
            presenter.IsResizable = presenter.IsMaximizable = presenter.IsMinimizable = false;
            window.AppWindow.SetPresenter(presenter);
            window.ExtendsContentIntoTitleBar = true;
            window.AppWindow.TitleBar.PreferredHeightOption = TitleBarHeightOption.Collapsed;
            // A window of its own, not owned by its Binder window: it has a taskbar button and an Alt+Tab entry, other
            // windows can cover it, and it moves to any monitor or desktop on its own.
            window.Title = Title is { Length: > 0 } t && t != "Binder" ? t + " - Binder" : "Binder";
            try { window.AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "Assets", "Binder.ico")); }
            catch (Exception ex) when (ex is IOException or System.Runtime.InteropServices.COMException or ArgumentException) { }
            int round = 2; // DWMWCP_ROUND
            DwmSetWindowAttribute(hwnd, 33, ref round, sizeof(int));
            nonClient = InputNonClientPointerSource.GetForWindowId(window.AppWindow.Id);

            // A first size from measuring; Fit corrects it once the content is laid out.
            root.Measure(new Windows.Foundation.Size(width, double.PositiveInfinity));
            double height = Math.Max(120, root.DesiredSize.Height);
            var size = new SizeInt32((int)Math.Ceiling(width * Scale), (int)Math.Ceiling(height * Scale));
            window.AppWindow.ResizeClient(size);
            if (owner is not null)
            {
                // Opens over its Binder window, which takes no input meanwhile (a click on it brings this forward).
                var at = owner.AppWindow.Position;
                var outer = owner.AppWindow.Size;
                window.AppWindow.Move(new PointInt32(at.X + (outer.Width - size.Width) / 2, at.Y + Math.Max(40, (outer.Height - size.Height) / 2 - 40)));
                if (Blocking)
                {
                    EnableWindow(ownerHwnd, false);
                    forward = new ForwardClicks(ownerHwnd, () => window.DispatcherQueue.TryEnqueue(Nudge));
                }
            }
            shown = true;
            window.Activate();
            await done.Task;
        }
        finally { if (Blocking) Dialogs.Leave(this); }
        return Accepted;
    }

    /// <summary>Brings an open modal to the front.</summary>
    public void Activate()
    {
        if (shown && !closed) window.Activate();
    }

    /// <summary>Its locked Binder window was clicked: like Windows' own dialogs, it comes forward, blinks and beeps.</summary>
    internal void Nudge()
    {
        if (!shown || closed) return;
        window.Activate();
        MessageBeep(0 /* MB_OK: the default beep */);
        var flash = new FLASHWINFO { cbSize = (uint)Marshal.SizeOf<FLASHWINFO>(), hwnd = Handle, dwFlags = 1 /* FLASHW_CAPTION */, uCount = 3, dwTimeout = 70 };
        FlashWindowEx(ref flash);
        // The frame flash is faint with a collapsed title bar: the content blinks too.
        if (blinking) return;
        blinking = true;
        int step = 0;
        var timer = window.DispatcherQueue.CreateTimer();
        timer.Interval = TimeSpan.FromMilliseconds(70);
        timer.Tick += (t, _) =>
        {
            step++;
            root.Opacity = step % 2 == 1 ? 0.55 : 1;
            if (step >= 6 || closed) { root.Opacity = 1; t.Stop(); blinking = false; }
        };
        timer.Start();
    }
    private bool blinking;

    [StructLayout(LayoutKind.Sequential)]
    private struct FLASHWINFO { public uint cbSize; public nint hwnd; public uint dwFlags, uCount, dwTimeout; }
    [DllImport("user32.dll")] private static extern bool FlashWindowEx(ref FLASHWINFO info);
    [DllImport("user32.dll")] private static extern bool MessageBeep(uint type);

    /// <summary>Answers the modal and closes it.</summary>
    public void Close(bool accepted)
    {
        if (closed) return;
        Accepted = accepted;
        Finished(); // the owner must take input again before this window goes, or Windows activates another app
        window.Close();
    }

    private void Finished()
    {
        if (closed) return;
        closed = true;
        nonClient = null;
        forward?.Dispose();
        forward = null;
        if (owner is not null && Blocking)
        {
            nint ownerHwnd = WindowNative.GetWindowHandle(owner);
            EnableWindow(ownerHwnd, true);
            SetForegroundWindow(ownerHwnd);
        }
        done.TrySetResult();
    }

    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(nint window, uint attribute, ref int value, int size);
    [DllImport("user32.dll")] private static extern bool EnableWindow(nint hwnd, bool enable);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(nint hwnd);
}

/// <summary>
/// While a modal locks its Binder window: a click on that (disabled) window, or the window being activated from the
/// taskbar or Alt+Tab, brings the modal forward. Windows does this itself only for an owned modal, and Binder's are not
/// owned. A disabled window's click arrives as WM_SETCURSOR with HTERROR and the button-down message.
/// </summary>
internal sealed class ForwardClicks : IDisposable
{
    private static nuint nextId = 0xB1D0;
    private readonly nint hwnd;
    private readonly nuint id = nextId++;
    private readonly SubclassProc proc; // kept alive: Windows calls it
    private readonly Action bringForward;
    private bool removed;

    public ForwardClicks(nint hwnd, Action bringForward)
    {
        this.hwnd = hwnd;
        this.bringForward = bringForward;
        proc = Proc;
        SetWindowSubclass(hwnd, proc, id, 0);
    }

    private nint Proc(nint h, uint msg, nint wParam, nint lParam, nuint _, nuint __)
    {
        if (Binder.Core.Shell.LockedWindowInput.IsAttempt(msg, wParam, lParam)) bringForward();
        return DefSubclassProc(h, msg, wParam, lParam);
    }

    public void Dispose()
    {
        if (removed) return;
        removed = true;
        RemoveWindowSubclass(hwnd, proc, id);
    }

    private delegate nint SubclassProc(nint hwnd, uint msg, nint wParam, nint lParam, nuint id, nuint data);
    [DllImport("comctl32.dll")] private static extern bool SetWindowSubclass(nint hwnd, SubclassProc proc, nuint id, nuint data);
    [DllImport("comctl32.dll")] private static extern bool RemoveWindowSubclass(nint hwnd, SubclassProc proc, nuint id);
    [DllImport("comctl32.dll")] private static extern nint DefSubclassProc(nint hwnd, uint msg, nint wParam, nint lParam);
}

/// <summary>
/// Binder's modals: one look for all of them (window buttons, icon badge, title, message, pill buttons; in the
/// window's theme), and one place that knows a modal is open over a window (<see cref="IsOpen"/>).
/// </summary>
internal static class Dialogs
{
    private static readonly List<Modal> Open = [];

    /// <summary>True while a modal is shown over this window: the window's own shortcuts must not run.</summary>
    public static bool IsOpen(XamlRoot? root) => root is not null && Open.Any(m => m.OwnerRoot == root);

    /// <summary>A window shows one modal at a time: a second one waits its turn.</summary>
    internal static async Task Enter(Modal modal)
    {
        while (IsOpen(modal.OwnerRoot)) await Task.Delay(100);
        Open.Add(modal);
    }

    internal static void Leave(Modal modal) => Open.Remove(modal);

    private static Brush Res(string key) => (Brush)Application.Current.Resources[key];
    private static FontFamily Font(string key) => (FontFamily)Application.Current.Resources[key];

    /// <summary>A pill button that keeps its own colour under the pointer (a shade lighter; darker when pressed):
    /// WinUI's stock hover would swap the red or accent fill for grey and hide the label.</summary>
    internal static Button ActionButton(string text, bool primary, bool danger = false)
    {
        var fill = (SolidColorBrush)(danger ? Res("DangerBrush") : primary ? Res("AccentBrush") : Res("SecondaryButton"));
        var label = danger || primary ? Res("SelectedText") : Res("PrimaryText");
        var button = new Button
        {
            Content = text,
            MinWidth = 104,
            Height = 32,
            CornerRadius = new CornerRadius(16),
            Padding = new Thickness(18, 0, 18, 0),
            BorderThickness = new Thickness(0),
            FontFamily = Font("UiFontSemiBold"),
            FontSize = 13,
            Background = fill,
            Foreground = label,
            // Keyboard focus: a thin accent ring just outside the pill, not the stock thick white one.
            FocusVisualPrimaryBrush = danger || !primary ? Res("AccentBrush") : Res("PrimaryText"),
            FocusVisualPrimaryThickness = new Thickness(2),
            FocusVisualSecondaryThickness = new Thickness(0),
            FocusVisualMargin = new Thickness(-3),
        };
        button.Resources["ButtonBackgroundPointerOver"] = Shade(fill.Color, 0.12);
        button.Resources["ButtonBackgroundPressed"] = Shade(fill.Color, -0.12);
        button.Resources["ButtonForegroundPointerOver"] = label;
        button.Resources["ButtonForegroundPressed"] = label;
        button.Resources["ButtonBorderBrushPointerOver"] = button.Resources["ButtonBorderBrushPressed"] = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
        return button;
    }

    /// <summary>The colour moved towards white (positive) or black (negative) by <paramref name="amount"/>.</summary>
    private static SolidColorBrush Shade(Windows.UI.Color c, double amount)
    {
        byte Mix(byte v) => (byte)Math.Clamp(amount >= 0 ? v + (255 - v) * amount : v * (1 + amount), 0, 255);
        return new SolidColorBrush(Windows.UI.Color.FromArgb(c.A, Mix(c.R), Mix(c.G), Mix(c.B)));
    }

    /// <summary>The round icon beside a modal's title: red for something that can't be undone.</summary>
    private static Border Badge(string glyph, bool danger) => new()
    {
        Width = 40, Height = 40, CornerRadius = new CornerRadius(20), VerticalAlignment = VerticalAlignment.Top,
        Background = danger ? Res("DangerBrush") : Res("SecondaryButton"),
        Child = new FontIcon { Glyph = glyph, FontSize = 17, Foreground = danger ? Res("SelectedText") : Res("AccentBrush") },
    };

    internal static Grid Header(string title, string? message, string glyph, bool danger)
    {
        var text = new StackPanel { Spacing = 5, VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(new TextBlock { Text = title, FontSize = 16, FontFamily = Font("UiFontSemiBold"), TextWrapping = TextWrapping.Wrap, Foreground = Res("PrimaryText") });
        if (!string.IsNullOrEmpty(message))
            text.Children.Add(new TextBlock { Text = message, FontSize = 13, TextWrapping = TextWrapping.Wrap, Foreground = Res("SecondaryText") });
        var grid = new Grid { ColumnSpacing = 14, Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        Grid.SetColumn(text, 1);
        grid.Children.Add(Badge(glyph, danger));
        grid.Children.Add(text);
        return grid;
    }

    /// <summary>
    /// A Binder modal. <paramref name="accept"/> null = nothing to confirm (only the close button, shown as the main
    /// one). Enter runs the main action from a text box; a <paramref name="danger"/> modal starts on Cancel, so Enter
    /// can't destroy anything by accident. <paramref name="focus"/> takes the keyboard instead when given.
    /// </summary>
    public static Modal Create(XamlRoot root, string title, string? message = null, UIElement? body = null, string glyph = "",
        bool danger = false, string? accept = "OK", string cancel = "Cancel", Control? focus = null, double width = 420, bool? alarm = null)
    {
        Button? acceptButton = accept is null ? null : ActionButton(accept, primary: true, danger);
        var cancelButton = ActionButton(cancel, primary: accept is null);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Children = { cancelButton } };
        if (acceptButton is not null) buttons.Children.Add(acceptButton);
        var modal = new Modal(root, Header(title, message, glyph, alarm ?? danger), body, buttons, width) // alarm: a red badge without a red button
        {
            Title = title,
            Accept = acceptButton,
            First = focus ?? (danger || acceptButton is null ? cancelButton : acceptButton),
        };
        cancelButton.Click += (_, _) => modal.Close(false);
        if (acceptButton is not null) acceptButton.Click += (_, _) => modal.Close(true);
        return modal;
    }

    /// <summary>"An item named … already exists". Null = the user cancelled the whole operation (Esc, close).</summary>
    /// <param name="ct">The operation's token: when it is cancelled (Cancel, or Servers turned off) the question closes.</param>
    public static async Task<(Resolution Choice, bool ApplyToAll)?> AskClashAsync(XamlRoot root, Clash clash, CancellationToken ct = default)
    {
        (Resolution, bool)? answer = null;
        Modal? modal = null;
        string name = Path.GetFileName(clash.Existing);
        string folder = Path.GetFileName(Path.GetDirectoryName(clash.Existing)?.TrimEnd('\\') ?? "") is { Length: > 0 } f ? f : Path.GetDirectoryName(clash.Existing) ?? "";
        var applyAll = new CheckBox { Content = "Apply to all", Foreground = Res("SecondaryText") };

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
        Button Add(string text, Resolution r, bool primary)
        {
            var b = ActionButton(text, primary);
            b.Click += (_, _) => { answer = (r, applyAll.IsChecked == true); modal!.Close(true); };
            buttons.Children.Add(b);
            return b;
        }
        Add("Skip", Resolution.Skip, false);
        // Replace is only offered when it is safe: never for a file against a folder, or two items of one paste.
        var keepBoth = Add("Keep Both", Resolution.KeepBoth, !clash.CanReplace);
        var main = clash.CanReplace
            ? Add(clash.BothFolders ? "Merge" : "Replace", clash.BothFolders ? Resolution.Merge : Resolution.Replace, true)
            : keepBoth;

        var footer = new Grid();
        footer.Children.Add(applyAll);
        footer.Children.Add(buttons);
        modal = new Modal(root, Header($"An item named “{name}” already exists in “{folder}”.",
            !clash.CanReplace
                ? "One is a file and the other a folder (or both are part of this operation), so you can keep both or skip this item."
                : clash.BothFolders
                ? "Merge combines both folders; you'll be asked about any files with the same name."
                : "Replace it with the one you're moving, keep both, or skip this item.",
            "", danger: false), null, footer, 520) { First = main };
        var ui = Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread();
        using (ct.Register(() => ui.TryEnqueue(() => { if (!modal.IsClosed) modal.Close(false); })))
            await modal.ShowAsync();
        return ct.IsCancellationRequested ? null : answer;
    }

    /// <summary>An operation failed: what, why, and for several items a line each. True = the user chose Try Again.</summary>
    public static Task<bool> ShowProblemAsync(XamlRoot root, ProblemReport report, bool canRetry)
    {
        StackPanel? list = null;
        if (report.Lines.Count > 0)
        {
            list = new StackPanel { Spacing = 10 };
            foreach (var line in report.Lines)
            {
                var item = new StackPanel { Spacing = 2 };
                item.Children.Add(new TextBlock { Text = line.Name, FontSize = 13, FontFamily = Font("UiFontSemiBold"), Foreground = Res("PrimaryText"), TextTrimming = TextTrimming.CharacterEllipsis });
                item.Children.Add(new TextBlock { Text = line.Reason, FontSize = 12, Foreground = Res("SecondaryText"), TextWrapping = TextWrapping.Wrap });
                list.Children.Add(item);
            }
            if (report.More > 0)
                list.Children.Add(new TextBlock { Text = $"…and {report.More} more", FontSize = 12, Foreground = Res("SecondaryText") });
        }
        return Create(root, report.Title, report.Message, list, glyph: "\uE7BA", accept: canRetry ? "Try Again" : null,
            cancel: canRetry ? "Close" : "OK", width: 460, alarm: true).ShowAsync();
    }

    /// <summary>An operation has gone quiet. Esc, close and the default button keep waiting; the red one cancels it.</summary>
    public static Modal StallWarning(XamlRoot root, string verb, string? item, int seconds) =>
        Create(root, $"{verb} is taking a while",
            $"Windows hasn't reported any progress for {seconds} seconds{(string.IsNullOrEmpty(item) ? "" : $" on “{item}”")}. A very large folder, a slow or disconnected drive, or a program holding a file can cause this. This closes by itself if it gets going again.",
            glyph: "\uE916", danger: true, accept: "Cancel Operation", cancel: "Keep Waiting", width: 460, alarm: false);

    /// <summary>A saved edit of a server file whose server copy changed meanwhile. Null = don't save it now.</summary>
    public static async Task<Binder.Core.Remote.RemoteEditMode?> AskRemoteEditConflictAsync(XamlRoot root, string name, string host)
    {
        Binder.Core.Remote.RemoteEditMode? answer = null;
        Modal? modal = null;
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
        Button Add(string text, Binder.Core.Remote.RemoteEditMode? mode, bool primary, bool danger = false)
        {
            var b = ActionButton(text, primary, danger);
            b.Click += (_, _) => { answer = mode; modal!.Close(mode is not null); };
            buttons.Children.Add(b);
            return b;
        }
        var skip = Add("Don't Save", null, false);
        Add("Save as a Copy", Binder.Core.Remote.RemoteEditMode.AsCopy, true);
        Add("Replace It", Binder.Core.Remote.RemoteEditMode.Replace, false, danger: true);
        modal = new Modal(root, Header($"“{name}” changed on {host} since you opened it",
            "Replace it with your version (the server's changes are lost), save yours beside it, or don't save now. Your edit stays in the local copy either way.",
            "\uE7BA", danger: false), null, buttons, 520) { First = skip };
        await modal.ShowAsync();
        return answer;
    }

    /// <summary>Deleting on a server is always permanent (servers have no Recycle Bin). True = delete.</summary>
    public static Task<bool> ConfirmRemoteDeleteAsync(XamlRoot root, int count, string firstName, string host)
    {
        string what = count == 1 ? $"“{firstName}”" : $"{count} items";
        return Create(root, $"Delete {what} from {host}?", "Servers have no Recycle Bin, so this can't be undone.",
            glyph: "\uE74D", danger: true, accept: "Delete").ShowAsync();
    }

    /// <summary>Shift+Delete confirmation. True = delete permanently.</summary>
    public static Task<bool> ConfirmPermanentDeleteAsync(XamlRoot root, int count, string firstName, string? reason = null)
    {
        string what = count == 1 ? $"“{firstName}”" : $"{count} items";
        return Create(root, $"Permanently delete {what}?", (reason is null ? "" : reason + " ") + "You can't undo this action.",
            glyph: "", danger: true, accept: "Delete").ShowAsync();
    }
}
