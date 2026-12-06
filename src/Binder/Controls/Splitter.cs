using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;

namespace Binder.Controls;

/// <summary>A thin vertical grip with a resize cursor that reports horizontal drags.</summary>
public sealed partial class Splitter : Grid
{
    private double startX;
    private bool dragging;

    /// <summary>Total horizontal drag (DIPs) since the press.</summary>
    public event Action<double>? Dragged;
    public event Action? DragCompleted;
    public event Action? DragStarted;
    /// <summary>A double-click on the grip (a column divider fits its column to the content).</summary>
    public event Action? DoubleClicked;
    private DateTime lastPress;
    private double lastPressX;

    public Splitter()
    {
        Width = 7;
        Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
        ProtectedCursor = InputSystemCursor.Create(InputSystemCursorShape.SizeWestEast);
        PointerPressed += OnPressed;
        PointerMoved += OnMoved;
        PointerReleased += OnReleased;
        PointerCaptureLost += (_, _) => Finish();
    }

    private void OnPressed(object sender, PointerRoutedEventArgs e)
    {
        startX = e.GetCurrentPoint(null).Position.X;
        var now = DateTime.UtcNow;
        if ((now - lastPress).TotalMilliseconds <= GetDoubleClickTime() && Math.Abs(startX - lastPressX) < 6)
        {
            lastPress = default;
            DoubleClicked?.Invoke();
            e.Handled = true;
            return;
        }
        (lastPress, lastPressX) = (now, startX);
        dragging = CapturePointer(e.Pointer);
        if (dragging) DragStarted?.Invoke();
        e.Handled = true;
    }

    private void OnMoved(object sender, PointerRoutedEventArgs e)
    {
        if (!dragging) return;
        Dragged?.Invoke(e.GetCurrentPoint(null).Position.X - startX);
        e.Handled = true;
    }

    private void OnReleased(object sender, PointerRoutedEventArgs e)
    {
        ReleasePointerCapture(e.Pointer);
        Finish();
        e.Handled = true;
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern uint GetDoubleClickTime();

    private void Finish()
    {
        if (!dragging) return;
        dragging = false;
        DragCompleted?.Invoke();
    }
}
