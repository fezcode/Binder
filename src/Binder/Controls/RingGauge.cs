using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.Foundation;

namespace Binder.Controls;

/// <summary>
/// A round gauge: a track ring with a coloured arc from 12 o'clock for <see cref="Value"/> (0 to 1), and two lines
/// of text in the middle. <see cref="AnimateTo"/> sweeps the arc there with an ease-out, after an optional delay.
/// </summary>
public sealed partial class RingGauge : Grid
{
    private const double Thickness = 10;
    private readonly Ellipse track = new() { StrokeThickness = Thickness };
    private readonly Microsoft.UI.Xaml.Shapes.Path arc = new() { StrokeThickness = Thickness, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round };
    private readonly TextBlock big = new() { HorizontalAlignment = HorizontalAlignment.Center, FontSize = 20 };
    private readonly TextBlock small = new() { HorizontalAlignment = HorizontalAlignment.Center, FontSize = 11, Margin = new Thickness(0, -2, 0, 0) };
    private double value, from, to;
    private DateTime startAt;
    private TimeSpan duration;
    private bool animating;

    public RingGauge(double size)
    {
        Width = Height = size;
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { big, small } };
        Children.Add(track);
        Children.Add(arc);
        Children.Add(text);
        big.FontFamily = (FontFamily)Application.Current.Resources["UiFontSemiBold"];
        Unloaded += (_, _) => Stop();
    }

    public Brush Track { set => track.Stroke = value; }
    public Brush Fill { set => arc.Stroke = value; }
    public Brush TextBrush { set => big.Foreground = value; }
    public Brush SubtextBrush { set => small.Foreground = value; }
    public string Text { set => big.Text = value; }
    public string Subtext { set => small.Text = value; }

    public double Value
    {
        get => value;
        set { this.value = Math.Clamp(value, 0, 1); Draw(); }
    }

    public void AnimateTo(double target, TimeSpan delay = default, double milliseconds = 700)
    {
        from = value;
        to = Math.Clamp(target, 0, 1);
        startAt = DateTime.UtcNow + delay;
        duration = TimeSpan.FromMilliseconds(milliseconds);
        if (!animating) { animating = true; CompositionTarget.Rendering += Tick; }
    }

    private void Stop()
    {
        if (!animating) return;
        animating = false;
        CompositionTarget.Rendering -= Tick;
    }

    private void Tick(object? sender, object e)
    {
        double t = (DateTime.UtcNow - startAt) / duration;
        if (t < 0) return;
        if (t >= 1) { Value = to; Stop(); return; }
        Value = from + (to - from) * (1 - Math.Pow(1 - t, 3)); // ease out
    }

    private void Draw()
    {
        double r = (Width - Thickness) / 2, c = Width / 2;
        if (value <= 0.001) { arc.Data = null; return; }
        // A full circle can't be one arc (start = end): stop a hair short.
        double angle = Math.Min(value, 0.9999) * 2 * Math.PI;
        var figure = new PathFigure { StartPoint = new Point(c, c - r), IsClosed = false };
        figure.Segments.Add(new ArcSegment
        {
            Point = new Point(c + r * Math.Sin(angle), c - r * Math.Cos(angle)),
            Size = new Size(r, r),
            IsLargeArc = angle > Math.PI,
            SweepDirection = SweepDirection.Clockwise,
        });
        var geometry = new PathGeometry();
        geometry.Figures.Add(figure);
        arc.Data = geometry;
    }
}
