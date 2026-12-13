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

    private void RenderOperationsIfOpen()
    {
        if (OperationsFlyout.IsOpen) RenderOperations();
    }

    private void RenderOperations()
    {
        OperationsList.Children.Clear();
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
        string title = r.State == OpState.Running ? r.Detail ?? r.Title : r.Title;
        text.Children.Add(new TextBlock { Text = title, FontSize = 13, Foreground = Res("PrimaryText"), TextTrimming = TextTrimming.CharacterEllipsis });
        if (r.State == OpState.Running)
        {
            text.Children.Add(new ProgressBar
            {
                Minimum = 0, Maximum = 1, Value = Math.Max(r.Fraction, 0), IsIndeterminate = r.Fraction < 0,
                Foreground = Res("AccentBrush"), CornerRadius = new CornerRadius(3),
            });
            if (r.Stats.Bytes is > 0)
            {
                // The same speed graph as its details window, small.
                var graph = new SpeedGraph(220, 30, label: false) { HorizontalAlignment = HorizontalAlignment.Left };
                graph.Show(r);
                text.Children.Add(graph);
            }
            text.Children.Add(new TextBlock { Text = r.Summary(System.Globalization.CultureInfo.CurrentCulture), FontSize = 12, Foreground = Res("SecondaryText") });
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
            text.Children.Add(new TextBlock
            {
                Text = r.Summary(System.Globalization.CultureInfo.CurrentCulture), FontSize = 12, TextWrapping = TextWrapping.Wrap, MaxLines = 3,
                Foreground = r.State == OpState.Failed ? Res("PrimaryText") : Res("SecondaryText"),
            });
        }
        // The row itself opens the details (Cancel beside it stays its own button).
        var open = new Button
        {
            Content = text, Style = (Style)Application.Current.Resources["GhostButton"], Padding = new Thickness(8, 6, 8, 6), Margin = new Thickness(-8, 0, 0, 0),
            HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch, CornerRadius = new CornerRadius(8),
        };
        ToolTipService.SetToolTip(open, "Show details");
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(open, title + ", show details");
        open.Click += (_, _) => OpenOperationDetails(r);
        row.Children.Insert(0, open);
        return row;
    }
}
