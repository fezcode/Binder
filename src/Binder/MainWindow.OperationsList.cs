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
    private enum OpState { Running, Done, Cancelled, Failed }

    private sealed class OpRecord(string verb, string? subject)
    {
        public string Verb { get; } = verb;
        public string? Subject { get; } = subject;
        public string? Detail { get; set; }
        public double Fraction { get; set; } = -1; // unknown until the first report
        public OpState State { get; set; } = OpState.Running;
        public string? Problem { get; set; }
        public DateTime At { get; set; } = DateTime.Now;
    }

    private const int MaxOpRecords = 20;
    private readonly List<OpRecord> opRecords = [];
    private OpRecord? runningOp;

    void IOperationsHost.OperationBegan(string verb, string? subject)
    {
        runningOp = new OpRecord(verb, subject);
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
        runningOp.Fraction = Math.Clamp(fraction, 0, 1);
        OperationsRing.IsIndeterminate = false;
        OperationsRing.Value = runningOp.Fraction;
        RenderOperationsIfOpen();
    }

    void IOperationsHost.OperationEnded(bool cancelled, string? problem)
    {
        if (runningOp is null) return;
        runningOp.State = cancelled ? OpState.Cancelled : problem is not null ? OpState.Failed : OpState.Done;
        runningOp.Problem = problem;
        runningOp.At = DateTime.Now;
        runningOp = null;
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

    private UIElement OperationRow(OpRecord r)
    {
        var row = new Grid { ColumnSpacing = 10 };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var text = new StackPanel { Spacing = 4 };
        // Running: what it is doing right now. Finished: what was done ("Moved 3 items"), never the running wording.
        string title = r.State switch
        {
            OpState.Running => r.Detail ?? Binder.Core.Operations.OperationText.Title(r.Verb, r.Subject, done: false),
            OpState.Done => Binder.Core.Operations.OperationText.Title(r.Verb, r.Subject, done: true),
            _ => Binder.Core.Operations.OperationText.Title(r.Verb, r.Subject, done: false).TrimEnd('…'),
        };
        text.Children.Add(new TextBlock { Text = title, FontSize = 13, Foreground = Res("PrimaryText"), TextTrimming = TextTrimming.CharacterEllipsis });
        if (r.State == OpState.Running)
        {
            text.Children.Add(new ProgressBar
            {
                Minimum = 0, Maximum = 1, Value = Math.Max(r.Fraction, 0), IsIndeterminate = r.Fraction < 0,
                Foreground = Res("AccentBrush"), CornerRadius = new CornerRadius(3),
            });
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
            string status = r.State switch
            {
                OpState.Done => "Done",
                OpState.Cancelled => "Cancelled",
                _ => "Couldn't finish: " + r.Problem,
            };
            text.Children.Add(new TextBlock
            {
                Text = $"{status} · {r.At:t}", FontSize = 12, TextWrapping = TextWrapping.Wrap, MaxLines = 3,
                Foreground = r.State == OpState.Failed ? Res("PrimaryText") : Res("SecondaryText"),
            });
        }
        row.Children.Insert(0, text);
        return row;
    }
}
