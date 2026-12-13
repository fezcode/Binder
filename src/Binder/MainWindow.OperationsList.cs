using Binder.Core.Operations;
using Binder.Operations;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace Binder;

/// <summary>
/// The toolbar's Operations button: hidden until the window's first file operation, a ring while one runs, and on
/// click a list of what is running (progress, Cancel) and what finished recently (done, cancelled, or what failed).
/// </summary>
public sealed partial class MainWindow
{
    private const int MaxOpRecords = 20;
    private readonly List<OperationRecord> opRecords = [];
    private OperationRecord? runningOp;
    private Microsoft.UI.Dispatching.DispatcherQueueTimer? opTicker;

    void IOperationsHost.OperationBegan(string verb, string? subject, string? route)
    {
        runningOp = new OperationRecord(verb, subject, route);
        if (opTicker is null)
        {
            // Once a second while one runs: a point on its speed graph, and the row's speed and time left move on.
            opTicker = DispatcherQueue.CreateTimer();
            opTicker.Interval = TimeSpan.FromSeconds(1);
            opTicker.Tick += (_, _) =>
            {
                if (runningOp is null) { opTicker.Stop(); return; }
                runningOp.Stats.Tick(DateTime.UtcNow);
                RenderOperationsIfOpen();
            };
        }
        opTicker.Start();
        // Started: a toast once it has run half a second (a rename or a new folder is over before then).
        var began = runningOp;
        var startTimer = DispatcherQueue.CreateTimer();
        startTimer.Interval = TimeSpan.FromMilliseconds(500);
        startTimer.IsRepeating = false;
        startTimer.Tick += (_, _) => { if (runningOp == began) ShowToast(began, started: true); };
        startTimer.Start();
        opRecords.Insert(0, runningOp);
        if (opRecords.Count > MaxOpRecords) opRecords.RemoveAt(opRecords.Count - 1);
        OperationsPill.Visibility = Visibility.Visible;
        OperationsRing.Visibility = Visibility.Visible;
        OperationsRing.IsIndeterminate = true;
        ShowOperationsIcon();
        RenderOperationsIfOpen();
    }

    void IOperationsHost.ShowProgress(string? text, double fraction)
    {
        if (runningOp is null || text is null) return; // null: a clash prompt is open; the list keeps the last state
        runningOp.Detail = text == runningOp.Verb + "…" ? null : text; // nothing reported yet: the row's own wording names the items
        OperationsRing.IsIndeterminate = false;
        OperationsRing.Value = Math.Clamp(fraction, 0, 1);
        RenderOperationsIfOpen();
    }

    void IOperationsHost.OperationProgress(OpProgress p, double fraction) =>
        runningOp?.Stats.Update(DateTime.UtcNow, fraction, p.DoneItems, p.TotalItems, p.CurrentName);

    void IOperationsHost.OperationMeasured(Measurement m) => runningOp?.Stats.Measured(m.Files, m.Bytes);

    void IOperationsHost.OperationEnded(bool cancelled, string? problem)
    {
        if (runningOp is null) return;
        var ended = runningOp;
        ended.State = cancelled ? OpState.Cancelled : problem is not null ? OpState.Failed : OpState.Done;
        ended.Problem = problem;
        ended.At = DateTime.Now;
        if (ended.State == OpState.Done) ended.Stats.Update(DateTime.UtcNow, 1, ended.Stats.TotalItems, ended.Stats.TotalItems, null);
        ended.Stats.Finish(DateTime.UtcNow);
        runningOp = null;
        opTicker?.Stop();
        ended.Details?.Refresh();
        OperationsRing.Visibility = Visibility.Collapsed;
        if (problem is not null && !OperationsFlyout.IsOpen) unseenProblem = true;
        ShowOperationsIcon();
        RenderOperationsIfOpen();
        // Instant ones (a rename, a new folder) end before anyone waits on them: no toast for those.
        if (ended.State == OpState.Done && ended.Stats.Elapsed(DateTime.UtcNow) >= TimeSpan.FromSeconds(1)) ShowToast(ended, started: false);
    }

    private const double ToastSeconds = 5;
    private Border? doneToast;
    private Microsoft.UI.Dispatching.DispatcherQueueTimer? toastTimer;

    /// <summary>The start toast's second line: where it goes, and that the list follows it.</summary>
    private static string StartLine(OperationRecord r) =>
        r.Route is { } route ? char.ToUpper(route[0]) + route[1..] : "Started · click for details";

    /// <summary>
    /// Started ("Moving 3 items…") or done ("Moved 3 items") in the window's bottom-right corner for 5 seconds, a bar along its bottom filling as they pass.
    /// The pointer over it holds it; a click opens the operation's details.
    /// </summary>
    private void ShowToast(OperationRecord r, bool started)
    {
        HideDoneToast();
        var bar = new ProgressBar
        {
            Minimum = 0, Maximum = ToastSeconds, Value = 0, Height = 3, MinHeight = 3, CornerRadius = new CornerRadius(0),
            Foreground = Res("AccentBrush"), Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent), VerticalAlignment = VerticalAlignment.Bottom,
        };
        var text = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(new TextBlock { Text = started ? OperationText.Title(r.Verb, r.Subject, done: false) : r.Title, FontSize = 13, FontWeight = FontWeights.SemiBold, Foreground = Res("PrimaryText"), TextTrimming = TextTrimming.CharacterEllipsis });
        text.Children.Add(new TextBlock { Text = started ? StartLine(r) : r.Summary(System.Globalization.CultureInfo.CurrentCulture), FontSize = 12, Foreground = Res("SecondaryText"), TextTrimming = TextTrimming.CharacterEllipsis });
        var content = new Grid { ColumnSpacing = 12, Padding = new Thickness(14, 12, 14, 14) };
        content.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        content.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        content.Children.Add(new Border
        {
            Width = 30, Height = 30, CornerRadius = new CornerRadius(15), Background = Res("AccentBrush"), VerticalAlignment = VerticalAlignment.Center,
            Child = new FontIcon { Glyph = started ? "\uE8CB" : "\uE73E", FontSize = 14, Foreground = Res("SelectedText") },
        });
        Grid.SetColumn(text, 1);
        content.Children.Add(text);
        var toast = doneToast = new Border
        {
            Width = 320, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 20, 20),
            Background = Res("PopupBackground"), BorderBrush = Res("BannerBorder"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12),
            Child = new Grid { Children = { content, bar } },
        };
        ToolTipService.SetToolTip(toast, "Show details");
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(toast, r.Title);
        Grid.SetRowSpan(toast, Math.Max(1, Root.RowDefinitions.Count));
        Grid.SetColumnSpan(toast, Math.Max(1, Root.ColumnDefinitions.Count));
        Canvas.SetZIndex(toast, 1000);

        bool held = false;
        toast.PointerEntered += (_, _) => held = true;
        toast.PointerExited += (_, _) => held = false;
        toast.Tapped += (_, _) => { HideDoneToast(); OpenOperationDetails(r); };
        Root.Children.Add(toast);

        var timer = toastTimer = DispatcherQueue.CreateTimer();
        timer.Interval = TimeSpan.FromMilliseconds(40);
        var last = DateTime.UtcNow;
        timer.Tick += (_, _) =>
        {
            var now = DateTime.UtcNow;
            if (!held) bar.Value = Math.Min(ToastSeconds, bar.Value + (now - last).TotalSeconds);
            last = now;
            if (bar.Value >= ToastSeconds) HideDoneToast();
        };
        timer.Start();
    }

    private void HideDoneToast()
    {
        toastTimer?.Stop();
        toastTimer = null;
        if (doneToast is not null) Root.Children.Remove(doneToast);
        doneToast = null;
    }

    /// <summary>A failure the user hasn't looked at in the list yet: the button shows a warning until they do.</summary>
    private bool unseenProblem;

    /// <summary>The button's picture says what state things are in: a checklist when idle, transfer arrows inside the
    /// ring while something runs, a red warning after a failure.</summary>
    private void ShowOperationsIcon()
    {
        bool running = runningOp is not null;
        OperationsIcon.Glyph = running ? "\uE8CB" : unseenProblem ? "\uE7BA" : "\uE9D5";
        OperationsIcon.FontSize = running ? 11 : 16;
        if (unseenProblem && !running) OperationsIcon.Foreground = Res("DangerBrush");
        else OperationsIcon.ClearValue(FontIcon.ForegroundProperty);
        string tip = running ? "Operations: one is running" : unseenProblem ? "Operations: one couldn't finish" : "Operations";
        ToolTipService.SetToolTip(OperationsButton, tip);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(OperationsButton, tip);
    }

    private void OperationsFlyoutOpening(object? sender, object e)
    {
        unseenProblem = false;
        ShowOperationsIcon();
        RenderOperations();
    }

    /// <summary>A row's parts that change while it runs: updated in place, so the row under the pointer is never
    /// replaced (rebuilt on every report, a click on it never landed: press and release met different buttons).</summary>
    private sealed class OpRow(OpState builtFor, bool withGraph, TextBlock title, TextBlock summary, ProgressBar? bar, SpeedGraph? graph)
    {
        public OpState BuiltFor { get; } = builtFor;
        public bool WithGraph { get; } = withGraph;
        public TextBlock Title { get; } = title;
        public TextBlock Summary { get; } = summary;
        public ProgressBar? Bar { get; } = bar;
        public SpeedGraph? Graph { get; } = graph;
    }

    private readonly List<(OperationRecord Record, OpRow Row)> shownRows = [];

    private void RenderOperationsIfOpen()
    {
        if (!OperationsFlyout.IsOpen) return;
        bool same = shownRows.Count == opRecords.Count && shownRows.Select(x => x.Record).SequenceEqual(opRecords)
            && shownRows.All(x => x.Row.BuiltFor == x.Record.State && x.Row.WithGraph == HasGraph(x.Record));
        if (!same) { RenderOperations(); return; }
        foreach (var (r, row) in shownRows) UpdateRow(r, row);
    }

    private static bool HasGraph(OperationRecord r) => r.State == OpState.Running && r.Stats.Bytes is > 0;

    private static void UpdateRow(OperationRecord r, OpRow row)
    {
        row.Title.Text = r.State == OpState.Running ? r.Detail ?? r.Title : r.Title;
        row.Summary.Text = r.Summary(System.Globalization.CultureInfo.CurrentCulture);
        if (row.Bar is { } bar)
        {
            bar.IsIndeterminate = r.Fraction < 0;
            bar.Value = Math.Max(r.Fraction, 0);
        }
        row.Graph?.Show(r);
    }

    private void RenderOperations()
    {
        OperationsList.Children.Clear();
        shownRows.Clear();
        var header = new Grid();
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        header.Children.Add(new TextBlock { Text = "Operations", FontWeight = FontWeights.SemiBold, FontSize = 14, VerticalAlignment = VerticalAlignment.Center, Foreground = Res("PrimaryText") });
        if (opRecords.Any(r => r.State != OpState.Running))
        {
            var clear = new Button { Content = "Clear", Style = (Style)Application.Current.Resources["GhostButton"], Height = 26, Padding = new Thickness(10, 0, 10, 0), CornerRadius = new CornerRadius(13) };
            clear.Click += (_, _) =>
            {
                opRecords.RemoveAll(r => r.State != OpState.Running);
                if (opRecords.Count == 0) { OperationsFlyout.Hide(); OperationsPill.Visibility = Visibility.Collapsed; }
                else RenderOperations();
            };
            Grid.SetColumn(clear, 1);
            header.Children.Add(clear);
        }
        OperationsList.Children.Add(header);
        if (opRecords.Count == 0)
            OperationsList.Children.Add(new TextBlock { Text = "Nothing yet.", Foreground = Res("SecondaryText"), FontSize = 13 });
        foreach (var r in opRecords) OperationsList.Children.Add(OperationRow(r));
    }

    /// <summary>A row was clicked: its own window, with the numbers (brought forward if it is already open).</summary>
    private void OpenOperationDetails(OperationRecord r)
    {
        if (r.Details is { IsOpen: true } open) { open.Activate(); return; }
        var details = new OperationDetails(Root.XamlRoot, r, () =>
        {
            if (runningOp != r) return false;
            operations.CancelRunning();
            return true;
        });
        _ = details.ShowAsync();
    }

    private UIElement OperationRow(OperationRecord r)
    {
        var row = new Grid { ColumnSpacing = 10 };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var text = new StackPanel { Spacing = 4 };
        // Running: what it is doing right now. Finished: what was done ("Moved 3 items"), never the running wording.
        var titleText = new TextBlock { FontSize = 13, Foreground = Res("PrimaryText"), TextTrimming = TextTrimming.CharacterEllipsis };
        text.Children.Add(titleText);
        ProgressBar? bar = null;
        SpeedGraph? graph = null;
        TextBlock summary;
        if (r.State == OpState.Running)
        {
            bar = new ProgressBar { Minimum = 0, Maximum = 1, Foreground = Res("AccentBrush"), CornerRadius = new CornerRadius(3) };
            text.Children.Add(bar);
            if (HasGraph(r))
            {
                // The same speed graph as its details window, small.
                graph = new SpeedGraph(220, 30, label: false) { HorizontalAlignment = HorizontalAlignment.Left };
                text.Children.Add(graph);
            }
            summary = new TextBlock { FontSize = 12, Foreground = Res("SecondaryText") };
            text.Children.Add(summary);
            var cancel = new Button
            {
                Content = "Cancel", Style = (Style)Application.Current.Resources["GhostButton"], Height = 28, Padding = new Thickness(12, 0, 12, 0),
                Background = Res("SecondaryButton"), CornerRadius = new CornerRadius(14), VerticalAlignment = VerticalAlignment.Center,
            };
            cancel.Click += (_, _) => operations.CancelRunning();
            Grid.SetColumn(cancel, 1);
            row.Children.Add(cancel);
        }
        else
        {
            summary = new TextBlock
            {
                FontSize = 12, TextWrapping = TextWrapping.Wrap, MaxLines = 3,
                Foreground = r.State == OpState.Failed ? Res("PrimaryText") : Res("SecondaryText"),
            };
            text.Children.Add(summary);
        }
        var parts = new OpRow(r.State, graph is not null, titleText, summary, bar, graph);
        UpdateRow(r, parts);
        shownRows.Add((r, parts));
        // The row itself opens the details (Cancel beside it stays its own button).
        var open = new Button
        {
            Content = text, Style = (Style)Application.Current.Resources["GhostButton"], Padding = new Thickness(8, 6, 8, 6), Margin = new Thickness(-8, 0, 0, 0),
            HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch, CornerRadius = new CornerRadius(8),
        };
        ToolTipService.SetToolTip(open, "Show details");
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(open, r.Title + ", show details");
        open.Click += (_, _) => OpenOperationDetails(r);
        row.Children.Insert(0, open);
        return row;
    }
}
