using System.Runtime.InteropServices;
using Binder.Core.Settings;
using Microsoft.UI;
using Microsoft.UI.Composition;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Input;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Windows.Graphics;
using Windows.UI;
using WinRT.Interop;

namespace Binder;

/// <summary>Acrylic behind the whole window in the theme's window colour; the panels on top are mostly opaque.</summary>
/// <param name="transparency">0 = solid tint, 1 = the clearest acrylic.</param>
internal sealed class BinderBackdrop(Color tint, double transparency) : SystemBackdrop
{
    private DesktopAcrylicController? controller;

    /// <summary>
    /// Changes colour and see-through amount in place. Replacing the window's SystemBackdrop on every slider
    /// step instead crashed: Windows called back into an already-disconnected backdrop.
    /// </summary>
    public void Update(Color newTint, double newTransparency)
    {
        tint = newTint;
        transparency = newTransparency;
        if (controller is not null) Configure(controller);
    }

    private void Configure(DesktopAcrylicController c)
    {
        float clarity = (float)Math.Clamp(transparency, 0, 1);
        c.TintColor = tint;
        c.FallbackColor = tint;
        c.TintOpacity = 1f - clarity;
        c.LuminosityOpacity = Math.Max(0.1f, 1f - clarity * 0.8f);
    }

    protected override void OnTargetConnected(ICompositionSupportsSystemBackdrop target, XamlRoot root)
    {
        base.OnTargetConnected(target, root);
        controller = new DesktopAcrylicController();
        Configure(controller);
        controller.SetSystemBackdropConfiguration(GetDefaultSystemBackdropConfiguration(target, root));
        controller.AddSystemBackdropTarget(target);
    }

    protected override void OnDefaultSystemBackdropConfigurationChanged(ICompositionSupportsSystemBackdrop target, XamlRoot xamlRoot)
    {
        // Can arrive after disconnection (target gone); the base implementation then throws.
        if (controller is null || target is null || xamlRoot is null) return;
        controller.SetSystemBackdropConfiguration(GetDefaultSystemBackdropConfiguration(target, xamlRoot));
    }

    protected override void OnTargetDisconnected(ICompositionSupportsSystemBackdrop target)
    {
        controller?.RemoveSystemBackdropTarget(target);
        controller?.Dispose();
        controller = null;
        base.OnTargetDisconnected(target);
    }
}

public sealed partial class MainWindow
{
    private InputNonClientPointerSource? nonClient;
    private readonly List<FrameworkElement> passthrough = [];
    private RectInt32 lastToolbarRect, lastButtonsRect;
    private OverlappedPresenter Frame => (OverlappedPresenter)AppWindow.Presenter;

    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(nint window, uint attribute, ref int value, int size);
    [DllImport("user32.dll")] private static extern uint GetDpiForWindow(nint hwnd);

    private void ConfigureChrome()
    {
        AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "Assets", "Binder.ico"));
        ExtendsContentIntoTitleBar = true;
        AppWindow.TitleBar.PreferredHeightOption = TitleBarHeightOption.Collapsed;
        Frame.PreferredMinimumWidth = 640;
        Frame.PreferredMinimumHeight = 400;
        int round = 2; // DWMWCP_ROUND
        DwmSetWindowAttribute(WindowNative.GetWindowHandle(this), 33, ref round, sizeof(int));
        ApplyWindowTheme();

        RestoreBounds();
        nonClient = InputNonClientPointerSource.GetForWindowId(AppWindow.Id);
        // Layout can still run while the window shuts down; touching the closed non-client source then
        // throws ObjectDisposedException inside a XAML callback and crashes the app. Stop updating regions first.
        AppWindow.Closing += (_, _) => nonClient = null;
        Closed += (_, _) => nonClient = null;

        Buttons.CloseRequested += (_, _) => Close();
        Buttons.MinimizeRequested += (_, _) => Frame.Minimize();
        Buttons.MaximizeRequested += (_, _) => ToggleMaximized();
        Buttons.SnapLayoutsRequested += (_, _) => Binder.Core.Shell.SnapLayouts.Show(WindowNative.GetWindowHandle(this));
        Activated += (_, e) => Buttons.IsWindowActive = WinButtons.IsWindowActive = e.WindowActivationState != WindowActivationState.Deactivated;
        WinButtons.CloseRequested += (_, _) => Close();
        WinButtons.MinimizeRequested += (_, _) => Frame.Minimize();
        WinButtons.MaximizeRequested += (_, _) => ToggleMaximized();
        WinButtons.SnapLayoutsRequested += (_, _) => Binder.Core.Shell.SnapLayouts.Show(WindowNative.GetWindowHandle(this));
        AppWindow.Changed += (_, a) => { if (a.DidPresenterChange || a.DidSizeChange) WinButtons.IsMaximized = Frame.State == OverlappedPresenterState.Maximized; };

        Root.SizeChanged += (_, _) => UpdateRegions();
        Root.Loaded += (_, _) =>
        {
            UpdateRegions();
            Root.XamlRoot.Changed += (_, _) => UpdateRegions();
        };
        Root.LayoutUpdated += (_, _) => UpdateRegionsIfMoved();
        ApplyWindowButtonsPosition(settings.WindowButtons, save: false);
    }

    /// <summary>Controls inside the draggable top strip that must still receive clicks.</summary>
    private void AddPassthrough(FrameworkElement element)
    {
        passthrough.Add(element);
        element.SizeChanged += (_, _) => UpdateRegions();
    }

    /// <summary>Windows style caption buttons (made once; shown instead of the circles when chosen).</summary>
    private readonly Controls.CaptionButtons WinButtons = new();

    private FrameworkElement ActiveButtons => settings.WindowButtons == WindowButtonsPosition.Windows ? WinButtons : Buttons;

    internal void ApplyWindowButtonsPosition(WindowButtonsPosition position, bool save = true)
    {
        LeftButtonsSlot.Child = null;
        RightButtonsSlot.Child = null;
        bool windows = position == WindowButtonsPosition.Windows;
        bool right = position == WindowButtonsPosition.Right || windows;
        (right ? RightButtonsSlot : LeftButtonsSlot).Child = windows ? WinButtons : Buttons;
        RightButtonsSlot.Visibility = right ? Visibility.Visible : Visibility.Collapsed;
        LeftButtonsSlot.Visibility = right ? Visibility.Collapsed : Visibility.Visible;
        // Windows style sits flush in the corner (out of the toolbar's padding), as in any Windows app.
        RightButtonsSlot.Padding = windows ? new Thickness(0) : new Thickness(6, 0, 4, 0);
        // Out of the toolbar's 10 px top/bottom and 12 px right padding: the buttons fill the strip's full height in
        // the corner, so their glyphs sit level with the pills, as in Windows apps with a tall title bar.
        RightButtonsSlot.Margin = windows ? new Thickness(8, -10, -12, -10) : new Thickness(0);
        RightButtonsSlot.VerticalAlignment = windows ? VerticalAlignment.Stretch : VerticalAlignment.Center;
        WinButtons.IsMaximized = Frame.State == OverlappedPresenterState.Maximized;
        // Mirrored on the right (green, yellow, red) so close sits at the window's outer edge.
        Buttons.Mirrored = right;
        settings.WindowButtons = position;
        if (save) SaveSettings();
        DispatcherQueue.TryEnqueue(UpdateRegions);
    }

    private void UpdateRegionsIfMoved()
    {
        if (Root.XamlRoot is null) return;
        if (!ToPixels(ToolbarHost).Equals(lastToolbarRect) || !ToPixels(ActiveButtons).Equals(lastButtonsRect)) UpdateRegions();
    }

    /// <summary>The toolbar strip and the sidebar's top strip drag the window; controls in them stay clickable.</summary>
    private void UpdateRegions()
    {
        if (nonClient is null || Root.XamlRoot is null) return;
        lastToolbarRect = ToPixels(ToolbarHost);
        lastButtonsRect = ToPixels(ActiveButtons);

        var caption = new List<RectInt32> { lastToolbarRect };
        if (LeftButtonsSlot.Visibility == Visibility.Visible) caption.Add(ToPixels(LeftButtonsSlot));

        var through = passthrough.Where(e => e.Visibility == Visibility.Visible && e.ActualWidth > 0).Select(ToPixels).ToList();
        through.Add(lastButtonsRect);
        try
        {
            nonClient.SetRegionRects(NonClientRegionKind.Caption, caption.ToArray());
            nonClient.SetRegionRects(NonClientRegionKind.Passthrough, through.ToArray());
        }
        catch (ObjectDisposedException)
        {
            nonClient = null; // the window is closing
        }
    }

    private RectInt32 ToPixels(FrameworkElement e)
    {
        double scale = Root.XamlRoot?.RasterizationScale ?? 1;
        var b = e.TransformToVisual(Root).TransformBounds(new Windows.Foundation.Rect(0, 0, e.ActualWidth, e.ActualHeight));
        return new RectInt32((int)Math.Round(b.X * scale), (int)Math.Round(b.Y * scale),
            (int)Math.Round(b.Width * scale), (int)Math.Round(b.Height * scale));
    }

    private void ToggleMaximized()
    {
        if (Frame.State == OverlappedPresenterState.Maximized) Frame.Restore();
        else Frame.Maximize();
    }

    private void RestoreBounds()
    {
        if (settings.WindowBounds is [var x, var y, var w, var h] && w >= 640 && h >= 400
            && DisplayArea.GetFromRect(new RectInt32(x, y, w, h), DisplayAreaFallback.None) is not null)
        {
            AppWindow.MoveAndResize(new RectInt32(x, y, w, h));
            return;
        }
        double scale = GetDpiForWindow(WindowNative.GetWindowHandle(this)) / 96.0;
        AppWindow.Resize(new SizeInt32((int)(1100 * scale), (int)(700 * scale)));
    }

    private void RememberBounds()
    {
        if (Frame.State != OverlappedPresenterState.Restored) return;
        var p = AppWindow.Position;
        var s = AppWindow.Size;
        settings.WindowBounds = [p.X, p.Y, s.Width, s.Height];
    }
}
