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

/// <summary>Dark acrylic behind the whole window; the panels on top are mostly opaque.</summary>
internal sealed class BinderBackdrop : SystemBackdrop
{
    private DesktopAcrylicController? controller;

    protected override void OnTargetConnected(ICompositionSupportsSystemBackdrop target, XamlRoot root)
    {
        base.OnTargetConnected(target, root);
        controller = new DesktopAcrylicController
        {
            TintColor = Color.FromArgb(255, 0x1C, 0x1C, 0x1E),
            FallbackColor = Color.FromArgb(255, 0x1C, 0x1C, 0x1E),
            TintOpacity = 0.86f,
            LuminosityOpacity = 0.9f,
        };
        controller.SetSystemBackdropConfiguration(GetDefaultSystemBackdropConfiguration(target, root));
        controller.AddSystemBackdropTarget(target);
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
        if (DesktopAcrylicController.IsSupported()) SystemBackdrop = new BinderBackdrop();
        else Root.Background = (Brush)Application.Current.Resources["WindowBackground"];

        RestoreBounds();
        nonClient = InputNonClientPointerSource.GetForWindowId(AppWindow.Id);

        Buttons.CloseRequested += (_, _) => Close();
        Buttons.MinimizeRequested += (_, _) => Frame.Minimize();
        Buttons.MaximizeRequested += (_, _) => ToggleMaximized();
        Buttons.SnapLayoutsRequested += (_, _) => SnapLayouts.Show(WindowNative.GetWindowHandle(this));
        Activated += (_, e) => Buttons.IsWindowActive = e.WindowActivationState != WindowActivationState.Deactivated;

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

    internal void ApplyWindowButtonsPosition(WindowButtonsPosition position, bool save = true)
    {
        LeftButtonsSlot.Child = null;
        RightButtonsSlot.Child = null;
        bool right = position == WindowButtonsPosition.Right;
        (right ? RightButtonsSlot : LeftButtonsSlot).Child = Buttons;
        RightButtonsSlot.Visibility = right ? Visibility.Visible : Visibility.Collapsed;
        LeftButtonsSlot.Visibility = right ? Visibility.Collapsed : Visibility.Visible;
        // Mirrored on the right (green, yellow, red) so close sits at the window's outer edge.
        Buttons.Mirrored = right;
        settings.WindowButtons = position;
        if (save) SaveSettings();
        DispatcherQueue.TryEnqueue(UpdateRegions);
    }

    private void UpdateRegionsIfMoved()
    {
        if (Root.XamlRoot is null) return;
        if (!ToPixels(ToolbarHost).Equals(lastToolbarRect) || !ToPixels(Buttons).Equals(lastButtonsRect)) UpdateRegions();
    }

    /// <summary>The toolbar strip and the sidebar's top strip drag the window; controls in them stay clickable.</summary>
    private void UpdateRegions()
    {
        if (nonClient is null || Root.XamlRoot is null) return;
        lastToolbarRect = ToPixels(ToolbarHost);
        lastButtonsRect = ToPixels(Buttons);

        var caption = new List<RectInt32> { lastToolbarRect };
        if (LeftButtonsSlot.Visibility == Visibility.Visible) caption.Add(ToPixels(LeftButtonsSlot));
        nonClient.SetRegionRects(NonClientRegionKind.Caption, caption.ToArray());

        var through = passthrough.Where(e => e.Visibility == Visibility.Visible && e.ActualWidth > 0).Select(ToPixels).ToList();
        through.Add(lastButtonsRect);
        nonClient.SetRegionRects(NonClientRegionKind.Passthrough, through.ToArray());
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

/// <summary>
/// Opens the Windows 11 snap layouts flyout for a window by sending Win+Z. Only when that window is in the
/// foreground, so the flyout never targets another app.
/// </summary>
internal static class SnapLayouts
{
    [StructLayout(LayoutKind.Sequential)]
    private struct INPUT { public uint type; public KEYBDINPUT ki; private readonly long pad1, pad2; }
    [StructLayout(LayoutKind.Sequential)]
    private struct KEYBDINPUT { public ushort wVk, wScan; public uint dwFlags, time; public nint dwExtraInfo; }

    [DllImport("user32.dll")] private static extern uint SendInput(uint count, INPUT[] inputs, int size);
    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();

    private const ushort VK_LWIN = 0x5B, VK_Z = 0x5A;
    private const uint KEYUP = 0x2;

    public static void Show(nint window)
    {
        if (GetForegroundWindow() != window) return;
        INPUT Key(ushort vk, bool up) => new() { type = 1, ki = new KEYBDINPUT { wVk = vk, dwFlags = up ? KEYUP : 0 } };
        var inputs = new[] { Key(VK_LWIN, false), Key(VK_Z, false), Key(VK_Z, true), Key(VK_LWIN, true) };
        SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<INPUT>());
    }
}
