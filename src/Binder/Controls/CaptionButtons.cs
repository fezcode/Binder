using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace Binder.Controls;

/// <summary>
/// Windows 11 style caption buttons — minimize, maximize/restore, close — for the top-right corner: 46×32 each,
/// a soft hover, and close turning red. Resting on maximize raises <see cref="SnapLayoutsRequested"/>, as Windows does.
/// </summary>
public sealed partial class CaptionButtons : StackPanel
{
    private readonly Button minimize, maximize, close;
    private readonly FontIcon maximizeGlyph;
    private readonly DispatcherTimer snapTimer = new() { Interval = TimeSpan.FromMilliseconds(600) };
    private bool active = true;

    public event EventHandler? CloseRequested;
    public event EventHandler? MinimizeRequested;
    public event EventHandler? MaximizeRequested;
    public event EventHandler? SnapLayoutsRequested;

    public CaptionButtons()
    {
        Orientation = Orientation.Horizontal;
        VerticalAlignment = VerticalAlignment.Top;
        minimize = Make("", "Minimize", out _);
        maximize = Make("", "Maximize", out maximizeGlyph);
        close = Make("", "Close", out _, closeButton: true);
        minimize.Click += (_, _) => MinimizeRequested?.Invoke(this, EventArgs.Empty);
        maximize.Click += (_, _) => { snapTimer.Stop(); MaximizeRequested?.Invoke(this, EventArgs.Empty); };
        close.Click += (_, _) => CloseRequested?.Invoke(this, EventArgs.Empty);
        maximize.PointerEntered += (_, _) => snapTimer.Start();
        maximize.PointerExited += (_, _) => snapTimer.Stop();
        snapTimer.Tick += (_, _) => { snapTimer.Stop(); SnapLayoutsRequested?.Invoke(this, EventArgs.Empty); };
        Children.Add(minimize);
        Children.Add(maximize);
        Children.Add(close);
    }

    private static Button Make(string glyph, string name, out FontIcon icon, bool closeButton = false)
    {
        icon = new FontIcon { Glyph = glyph, FontSize = 10, FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets") };
        var button = new Button
        {
            Width = 46, Height = 32, Padding = new Thickness(0), CornerRadius = new CornerRadius(0), BorderThickness = new Thickness(0),
            Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent), Content = icon,
        };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(button, name);
        ToolTipService.SetToolTip(button, name);
        if (closeButton)
        {
            // Windows' red close button: its own hover and pressed colours, white glyph.
            var red = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 0xC4, 0x2B, 0x1C));
            var pressed = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 0xB2, 0x27, 0x1A));
            var white = new SolidColorBrush(Microsoft.UI.Colors.White);
            button.Resources["ButtonBackgroundPointerOver"] = red;
            button.Resources["ButtonBackgroundPressed"] = pressed;
            button.Resources["ButtonForegroundPointerOver"] = white;
            button.Resources["ButtonForegroundPressed"] = white;
        }
        return button;
    }

    /// <summary>Restore glyph while the window is maximized.</summary>
    public bool IsMaximized
    {
        set
        {
            maximizeGlyph.Glyph = value ? "" : "";
            string name = value ? "Restore" : "Maximize";
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(maximize, name);
            ToolTipService.SetToolTip(maximize, name);
        }
    }

    /// <summary>Dimmed glyphs while the window is in the background, as Windows draws them.</summary>
    public bool IsWindowActive
    {
        get => active;
        set { active = value; Opacity = value ? 1 : 0.55; }
    }
}
