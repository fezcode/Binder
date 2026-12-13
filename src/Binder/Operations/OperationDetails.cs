using System.Globalization;
using Binder.Core.Operations;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;

namespace Binder.Operations;

internal enum OpState { Running, Done, Cancelled, Failed }

/// <summary>One operation in the toolbar's Operations list: what it is, how it went, and its numbers.</summary>
internal sealed class OperationRecord(string verb, string? subject, string? route)
{
    public string Verb { get; } = verb;
    public string? Subject { get; } = subject;
    public string? Route { get; } = route;
    public string? Detail { get; set; }
    public OpState State { get; set; } = OpState.Running;
    public string? Problem { get; set; }
    /// <summary>When it ended (local time); when it started while it runs.</summary>
    public DateTime At { get; set; } = DateTime.Now;
    public OperationStats Stats { get; } = new(DateTime.UtcNow);
    public double Fraction => Stats.Fraction;
    /// <summary>Its details window, while one is open.</summary>
    public OperationDetails? Details { get; set; }

    /// <summary>"Moving 3 items…" while it runs, "Moved 3 items" once done, "Moving 3 items" when it stopped short.</summary>
    public string Title => State switch
    {
        OpState.Running => OperationText.Title(Verb, Subject, done: false),
        OpState.Done => OperationText.Title(Verb, Subject, done: true),
        _ => OperationText.Title(Verb, Subject, done: false).TrimEnd('…'),
    };

    /// <summary>The short line under a row: "42% · 45 MB/s · About 2 minutes left" / "Done · 8:54 PM · took 1 min 12 s · 4.3 GB".</summary>
    public string Summary(CultureInfo c)
    {
        var now = DateTime.UtcNow;
        var parts = new List<string>();
        if (State == OpState.Running)
        {
            if (Fraction >= 0) parts.Add($"{Math.Floor(Fraction * 100)}%");
            if (Stats.Speed(now) is { } speed) parts.Add(OperationStats.Rate(speed, c));
            parts.Add(Stats.Remaining(now) is { } left ? OperationStats.Left(left).Replace("About", "about") + " left"
                : OperationStats.Duration(Stats.Elapsed(now)) + " so far");
            return string.Join(" · ", parts);
        }
        parts.Add(State switch { OpState.Done => "Done", OpState.Cancelled => "Cancelled", _ => "Couldn't finish" });
        parts.Add(At.ToString("t", c));
        parts.Add("took " + OperationStats.Duration(Stats.Elapsed(now)));
        if (Stats.Bytes is { } bytes && State == OpState.Done) parts.Add(Binder.Core.Formatting.SizeFormatter.Item(bytes, false, c));
        string line = string.Join(" · ", parts);
        return State == OpState.Failed && Problem is not null ? line + "\n" + Problem : line;
    }
}

/// <summary>
/// An operation's own window, opened from its row in the Operations list (like Explorer's "More details"): how far it
/// is, a graph of its speed, time elapsed and left, items and bytes left, the item it is on. It sits beside the Binder
/// window without blocking it; closing it leaves the operation running.
/// </summary>
internal sealed class OperationDetails
{
    private const double Width = 480;
    private static readonly CultureInfo C = CultureInfo.CurrentCulture;

    private readonly OperationRecord record;
    private readonly Func<bool> cancel;
    private readonly Modal modal;
    private readonly DispatcherQueueTimer timer;
    private readonly TextBlock title, percent, state;
    private readonly ProgressBar bar;
    private readonly SpeedGraph graph = new(Width - 44, 96, label: true);
    private readonly Grid facts = new() { ColumnSpacing = 16, RowSpacing = 6 };
    private readonly Button cancelButton, closeButton;

    private static Brush Res(string key) => (Brush)Application.Current.Resources[key];
    private static FontFamily Font(string key) => (FontFamily)Application.Current.Resources[key];

    /// <param name="cancel">Cancels the running operation (false when it is no longer the running one).</param>
    public OperationDetails(XamlRoot owner, OperationRecord record, Func<bool> cancel)
    {
        this.record = record;
        this.cancel = cancel;
        var header = Dialogs.Header(record.Title, record.Route is null ? null : char.ToUpper(record.Route[0]) + record.Route[1..], Glyph(record.Verb), danger: false);
        title = (TextBlock)((StackPanel)header.Children[1]).Children[0];

        percent = new TextBlock { FontSize = 20, FontFamily = Font("UiFontSemiBold"), Foreground = Res("PrimaryText") };
        state = new TextBlock { FontSize = 13, Foreground = Res("SecondaryText"), VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right };
        var top = new Grid { Children = { percent, state } };
        bar = new ProgressBar { Minimum = 0, Maximum = 1, Foreground = Res("AccentBrush"), CornerRadius = new CornerRadius(3) };

        facts.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        facts.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var body = new StackPanel { Spacing = 12, Children = { new StackPanel { Spacing = 6, Children = { top, bar } }, graph, facts } };

        cancelButton = Dialogs.ActionButton("Cancel Operation", primary: false);
        closeButton = Dialogs.ActionButton("Close", primary: true);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Children = { cancelButton, closeButton } };
        modal = new Modal(owner, header, body, buttons, Width) { Blocking = false, First = closeButton };
        closeButton.Click += (_, _) => modal.Close(false);
        cancelButton.Click += (_, _) => { if (this.cancel()) cancelButton.IsEnabled = false; };

        timer = owner.Content.DispatcherQueue.CreateTimer();
        timer.Interval = TimeSpan.FromMilliseconds(500);
        timer.Tick += (_, _) => Render();
        Render();
    }

    public bool IsOpen => !modal.IsClosed;

    public async Task ShowAsync()
    {
        record.Details = this;
        timer.Start();
        try { await modal.ShowAsync(); }
        finally
        {
            timer.Stop();
            if (record.Details == this) record.Details = null;
        }
    }

    public void Activate() => modal.Activate();

    /// <summary>The operation changed (a report, its end): show it now rather than at the next tick.</summary>
    public void Refresh() => Render();

    private static string Glyph(string verb) => verb switch
    {
        "Copying" => "\uE8C8",
        "Moving" => "\uE8DE",
        "Deleting" or "Moving to Recycle Bin" => "\uE74D",
        _ => "\uE8CB",
    };

    private void Render()
    {
        var s = record.Stats;
        var utc = DateTime.UtcNow;
        bool running = record.State == OpState.Running;
        title.Text = record.Title;
        double f = record.State == OpState.Done ? 1 : Math.Max(0, s.Fraction);
        percent.Text = running && s.Fraction < 0 ? "Starting…" : $"{Math.Floor(f * 100)}% complete";
        state.Text = record.State switch
        {
            OpState.Running => record.Detail?.StartsWith("Cancelling", StringComparison.Ordinal) == true ? "Cancelling…" : "",
            OpState.Done => "Done",
            OpState.Cancelled => "Cancelled",
            _ => "Couldn't finish",
        };
        bar.IsIndeterminate = running && s.Fraction < 0;
        bar.Value = f;
        bar.Foreground = record.State == OpState.Failed ? Res("DangerBrush") : Res("AccentBrush");

        graph.Show(record);

        facts.Children.Clear();
        facts.RowDefinitions.Clear();
        if (running && s.Current is { } name) Fact("Name", name);
        Fact("Time elapsed", OperationStats.Duration(s.Elapsed(utc)));
        if (running) Fact("Time remaining", s.Remaining(utc) is { } left ? OperationStats.Left(left) : "Working it out…");
        if (s.TotalItems > 0)
            Fact("Items", running ? $"{s.DoneItems:N0} of {s.TotalItems:N0} done · {s.ItemsLeft:N0} left" : $"{s.TotalItems:N0}");
        if (s.Files is { } files && s.Bytes is { } bytes)
        {
            string size = Binder.Core.Formatting.SizeFormatter.Item(bytes, false, C);
            Fact("Size", $"{files:N0} file{(files == 1 ? "" : "s")} · {size}");
            if (running && s.BytesDone is { } done)
                Fact("Size left", Binder.Core.Formatting.SizeFormatter.Item(Math.Max(0, bytes - done), false, C));
        }
        Fact("Started", s.Started.ToLocalTime().ToString("T", C));
        if (!running) Fact(record.State == OpState.Done ? "Finished" : "Stopped", record.At.ToString("T", C));
        if (record.State == OpState.Failed && record.Problem is { } problem) Fact("Problem", problem);

        cancelButton.Visibility = running ? Visibility.Visible : Visibility.Collapsed;
        if (!running) timer.Stop();
    }

    private void Fact(string label, string value)
    {
        int row = facts.RowDefinitions.Count;
        facts.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var l = new TextBlock { Text = label, FontSize = 13, Foreground = Res("SecondaryText") };
        var v = new TextBlock { Text = value, FontSize = 13, Foreground = Res("PrimaryText"), TextWrapping = TextWrapping.Wrap };
        Grid.SetRow(l, row);
        Grid.SetRow(v, row);
        Grid.SetColumn(v, 1);
        facts.Children.Add(l);
        facts.Children.Add(v);
    }
}

/// <summary>
/// An operation's speed as a filled line over "% complete" (as in Explorer: the line is where the operation has got
/// to, and reaches the right edge when it is done), with a dashed line at the current speed.
/// </summary>
internal sealed class SpeedGraph : Grid
{
    private static readonly CultureInfo C = CultureInfo.CurrentCulture;
    private readonly double width, height;
    private readonly Polygon area = new() { Opacity = 0.35 };
    private readonly Polyline line = new() { StrokeThickness = 1.5, StrokeLineJoin = PenLineJoin.Round };
    private readonly Line now = new() { StrokeThickness = 1, StrokeDashArray = [3, 3], X1 = 0 };
    private readonly TextBlock? label;

    private static Brush Res(string key) => (Brush)Application.Current.Resources[key];

    /// <param name="label">Shows "Speed: 45 MB/s" (or the average, once it ended) in the corner.</param>
    public SpeedGraph(double width, double height, bool label)
    {
        this.width = width;
        this.height = height;
        now.X2 = width;
        area.Fill = line.Stroke = Res("AccentBrush");
        now.Stroke = Res("SecondaryText");
        var grid = this;
        Children.Add(new Canvas { Width = width, Height = height, Children = { area, line, now } });
        if (label)
        {
            this.label = new TextBlock { FontSize = 12, Foreground = Res("PrimaryText"), HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 6, 10, 0) };
            grid.Children.Add(this.label);
        }
        Width = width;
        Height = height;
        CornerRadius = new CornerRadius(label ? 8 : 4);
        Background = Res("SecondaryButton");
    }

    public void Show(OperationRecord record)
    {
        var s = record.Stats;
        bool running = record.State == OpState.Running;
        double? speed = running ? s.Speed(DateTime.UtcNow) : s.AverageSpeed;
        if (label is not null)
            label.Text = speed is { } v ? (running ? "Speed: " : "Average: ") + OperationStats.Rate(v, C)
                : running && s.Bytes is null ? "Measuring…" : "";

        var points = s.History.ToList();
        if (running && speed is { } current && s.Fraction >= 0 && (points.Count == 0 || s.Fraction > points[^1].Fraction))
            points.Add(new SpeedPoint(s.Fraction, current));
        // The first point is taken a second in, when a fast copy is already well along: the line starts at 0% at that speed.
        if (points.Count > 0 && points[0].Fraction > 0) points.Insert(0, new SpeedPoint(0, points[0].Speed));
        double max = points.Count == 0 ? 0 : points.Max(p => p.Speed);
        var linePoints = new PointCollection();
        var areaPoints = new PointCollection();
        now.Visibility = Visibility.Collapsed;
        if (max > 0)
        {
            double Y(double v) => height - 3 - v / (max * 1.2) * (height - 6);
            double X(double f) => Math.Clamp(f, 0, 1) * width;
            areaPoints.Add(new Windows.Foundation.Point(X(points[0].Fraction), height));
            foreach (var p in points)
            {
                var at = new Windows.Foundation.Point(X(p.Fraction), Y(p.Speed));
                linePoints.Add(at);
                areaPoints.Add(at);
            }
            areaPoints.Add(new Windows.Foundation.Point(X(points[^1].Fraction), height));
            if (running && speed is { } c) { now.Y1 = now.Y2 = Y(c); now.Visibility = Visibility.Visible; }
        }
        line.Points = linePoints;
        area.Points = areaPoints;
    }
}
