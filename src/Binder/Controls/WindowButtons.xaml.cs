using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;

namespace Binder.Controls;

/// <summary>
/// The red/yellow/green window buttons: close, minimize, and maximize/restore. Resting the pointer on the
/// green circle raises <see cref="SnapLayoutsRequested"/> (the window opens Windows' snap layouts flyout).
/// </summary>
public sealed partial class WindowButtons : UserControl
{
    private bool active = true;
    private bool hovered;

    private readonly DispatcherTimer snapTimer = new() { Interval = TimeSpan.FromMilliseconds(600) };

    public event EventHandler? CloseRequested;
    public event EventHandler? MinimizeRequested;
    public event EventHandler? MaximizeRequested;
    /// <summary>Raised after the pointer rests on the green circle, like hovering a Windows maximize button.</summary>
    public event EventHandler? SnapLayoutsRequested;

    public WindowButtons()
    {
        InitializeComponent();
        snapTimer.Tick += (_, _) =>
        {
            snapTimer.Stop();
            SnapLayoutsRequested?.Invoke(this, EventArgs.Empty);
        };
    }

    /// <summary>False: close, minimize, maximize (left side). True: maximize, minimize, close (right side).</summary>
    public bool Mirrored
    {
        get => Group.Children[0] == MaximizeDot;
        set
        {
            if (value == Mirrored) return;
            Group.Children.Clear();
            foreach (var dot in value ? new[] { MaximizeDot, MinimizeDot, CloseDot } : [CloseDot, MinimizeDot, MaximizeDot])
                Group.Children.Add(dot);
        }
    }

    public bool IsWindowActive
    {
        get => active;
        set { active = value; Refresh(); }
    }

    private void SetHovered(bool value)
    {
        hovered = value;
        Refresh();
    }

    private void GroupEntered(object sender, PointerRoutedEventArgs e) => SetHovered(true);
    private void GroupExited(object sender, PointerRoutedEventArgs e) => SetHovered(false);
    private void CloseTapped(object sender, TappedRoutedEventArgs e) => CloseRequested?.Invoke(this, EventArgs.Empty);
    private void MinimizeTapped(object sender, TappedRoutedEventArgs e) => MinimizeRequested?.Invoke(this, EventArgs.Empty);
    private void MaximizeEntered(object sender, PointerRoutedEventArgs e) => snapTimer.Start();
    private void MaximizeExited(object sender, PointerRoutedEventArgs e) => snapTimer.Stop();

    private void MaximizeTapped(object sender, TappedRoutedEventArgs e)
    {
        snapTimer.Stop();
        MaximizeRequested?.Invoke(this, EventArgs.Empty);
    }

    private void Refresh()
    {
        bool colored = active || hovered;
        CloseFill.Fill = (Brush)Application.Current.Resources[colored ? "CloseButtonFill" : "InactiveButtonFill"];
        MinimizeFill.Fill = (Brush)Application.Current.Resources[colored ? "MinimizeButtonFill" : "InactiveButtonFill"];
        MaximizeFill.Fill = (Brush)Application.Current.Resources[colored ? "MaximizeButtonFill" : "InactiveButtonFill"];
        double glyph = hovered ? 1 : 0;
        CloseGlyph.Opacity = MinimizeGlyph.Opacity = MaximizeGlyph.Opacity = glyph;
    }
}
