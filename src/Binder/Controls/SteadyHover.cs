using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;

namespace Binder.Controls;

/// <summary>
/// A button's hover drawn by us instead of by its template. WinUI's Button animates its PointerOver/Pressed
/// brushes, and on Binder's transparent buttons that showed as a double flash (lit, faded, lit again). Here the
/// template's states are made transparent and <paramref name="highlight"/> (the button's content) shows one steady
/// colour while the pointer is on it.
/// </summary>
internal static class SteadyHover
{
    private static readonly SolidColorBrush Clear = new(Microsoft.UI.Colors.Transparent);

    public static void Apply(Button button, Border highlight, Brush hover, Brush pressed, Action<bool>? lit = null)
    {
        button.Content = highlight;
        button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        button.VerticalContentAlignment = VerticalAlignment.Stretch;
        highlight.Background = Clear;
        foreach (var key in new[] { "ButtonBackgroundPointerOver", "ButtonBackgroundPressed", "ButtonBorderBrushPointerOver", "ButtonBorderBrushPressed" })
            button.Resources[key] = Clear;
        if (Application.Current.Resources["PrimaryText"] is Brush text)
            foreach (var key in new[] { "ButtonForegroundPointerOver", "ButtonForegroundPressed" }) button.Resources[key] = text;

        void Show(Brush background, bool on) { highlight.Background = background; lit?.Invoke(on); }
        button.PointerEntered += (_, _) => { if (button.IsEnabled) Show(hover, true); };
        button.PointerExited += (_, _) => Show(Clear, false);
        button.PointerCaptureLost += (_, _) => Show(Clear, false);
        button.IsEnabledChanged += (_, _) => { if (!button.IsEnabled) Show(Clear, false); };
        button.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler((_, _) => Show(pressed, true)), true);
        button.AddHandler(UIElement.PointerReleasedEvent, new PointerEventHandler((_, _) => Show(hover, true)), true);
    }
}
