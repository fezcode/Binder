using Binder.Core.Model;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;

namespace Binder;

/// <summary>
/// Rubber-band selection in the List and Icons views. As in Finder, a box starts from empty space: drag and
/// everything it touches is selected, while dragging an item still moves it. With Box Select on Items (the button at
/// the bottom right) the box can start on top of items too, and items aren't dragged then. Ctrl flips the covered
/// items in the existing selection; near the top or bottom edge the list scrolls; a plain click on empty space clears
/// the selection.
/// </summary>
public sealed partial class MainWindow
{
    private ListViewBase? marqueeList;
    private ScrollViewer? marqueeScroller;
    private bool marqueePending, marqueeActive, marqueeToggle, marqueeOnEmpty;
    private Point marqueeStart, marqueeNow, marqueePointer; // start/now in content coordinates; pointer in the scroller
    private HashSet<int> marqueeBefore = [];
    private readonly HashSet<int> marqueeGridHits = [];
    private DispatcherTimer? marqueeScroll;

    private const double ListTop = 4, ListRowHeight = 24, EdgeZone = 24;

    private void ConfigureMarquee()
    {
        foreach (var list in new ListViewBase[] { FileList, IconGrid })
        {
            // Handled events too: the list and its items handle presses themselves.
            list.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler(MarqueePressed), true);
            list.AddHandler(UIElement.PointerMovedEvent, new PointerEventHandler(MarqueeMoved), true);
            list.AddHandler(UIElement.PointerReleasedEvent, new PointerEventHandler(MarqueeReleased), true);
            list.AddHandler(UIElement.PointerCaptureLostEvent, new PointerEventHandler((_, _) => EndMarquee()), true);
        }
        ApplyBoxSelectOnItems(settings.BoxSelectOnItems);
    }

    private void BoxSelectButtonClick(object sender, RoutedEventArgs e)
    {
        settings.BoxSelectOnItems = BoxSelectButton.IsChecked == true;
        SaveSettings();
        ApplyBoxSelectOnItems(settings.BoxSelectOnItems);
    }

    /// <summary>On: boxes may start on items, so items can't be dragged (they'd fight over the same press).</summary>
    private void ApplyBoxSelectOnItems(bool on)
    {
        BoxSelectButton.IsChecked = on;
        FileList.CanDragItems = !on;
        IconGrid.CanDragItems = !on;
    }

    /// <summary>True while a press might become (or is) a box: item drags must not start then.</summary>
    private bool MarqueeBusy => marqueePending || marqueeActive;

    private void MarqueePressed(object sender, PointerRoutedEventArgs e)
    {
        var list = (ListViewBase)sender;
        if (list != ActiveList || e.Pointer.PointerDeviceType != PointerDeviceType.Mouse) return;
        if (!e.GetCurrentPoint(list).Properties.IsLeftButtonPressed) return;
        var source = e.OriginalSource as DependencyObject;
        if (NeverStartsABox(source, list)) return; // expand arrow, scroll bars, the rename box
        bool onItem = ItemUnder(source, list) is not null;
        if (onItem && !settings.BoxSelectOnItems) return; // Finder: on an item a drag moves the item
        if (FindChild<ScrollViewer>(list) is not { } scroller) return;

        marqueeList = list;
        marqueeScroller = scroller;
        marqueeToggle = (InputKeyboardSource.GetKeyStateForCurrentThread(Windows.System.VirtualKey.Control) & Windows.UI.Core.CoreVirtualKeyStates.Down) != 0;
        marqueeOnEmpty = !onItem;
        marqueePointer = e.GetCurrentPoint(scroller).Position;
        marqueeStart = marqueeNow = ToContent(marqueePointer);
        marqueeBefore = SelectedIndices(list);
        marqueeGridHits.Clear();
        marqueePending = true;
    }

    private void MarqueeMoved(object sender, PointerRoutedEventArgs e)
    {
        if (!MarqueeBusy || sender != marqueeList || marqueeScroller is null) return;
        marqueePointer = e.GetCurrentPoint(marqueeScroller).Position;
        marqueeNow = ToContent(marqueePointer);
        if (marqueePending)
        {
            if (!Marquee.Started(marqueeStart.X, marqueeStart.Y, marqueeNow.X, marqueeNow.Y)) return;
            marqueePending = false;
            marqueeActive = true;
            marqueeList.CapturePointer(e.Pointer); // from here on the box owns the pointer
            MarqueeBox.Visibility = Visibility.Visible;
            marqueeScroll ??= CreateMarqueeScroller();
            marqueeScroll.Start();
        }
        UpdateMarquee();
        e.Handled = true;
    }

    private void MarqueeReleased(object sender, PointerRoutedEventArgs e)
    {
        if (sender != marqueeList) return;
        bool wasClick = marqueePending;
        if (marqueeActive) marqueeList?.ReleasePointerCapture(e.Pointer);
        EndMarquee();
        if (wasClick && marqueeOnEmpty && !marqueeToggle) ((ListViewBase)sender).SelectedItems.Clear(); // click on empty space
    }

    private void EndMarquee()
    {
        marqueePending = marqueeActive = false;
        marqueeScroll?.Stop();
        MarqueeBox.Visibility = Visibility.Collapsed;
    }

    /// <summary>The expand arrow, scroll bars and the rename box keep their own job.</summary>
    private static bool NeverStartsABox(DependencyObject? source, DependencyObject list)
    {
        for (var d = source; d is not null && d != list; d = VisualTreeHelper.GetParent(d))
            if (d is FrameworkElement { Tag: "chevron" } or ScrollBar or TextBox) return true;
        return false;
    }

    /// <summary>The row or tile under the press, or null on empty space.</summary>
    private static RowVm? ItemUnder(DependencyObject? source, DependencyObject list)
    {
        for (var d = source; d is not null && d != list; d = VisualTreeHelper.GetParent(d))
        {
            if (d is SelectorItem { Content: RowVm item }) return item;
            if (d is FrameworkElement { DataContext: RowVm vm } && d is not ListViewBase) return vm;
        }
        return null;
    }
    private Point ToContent(Point inScroller) =>
        new(inScroller.X + marqueeScroller!.HorizontalOffset, inScroller.Y + marqueeScroller.VerticalOffset);

    private void UpdateMarquee()
    {
        if (marqueeList is not { } list || marqueeScroller is not { } scroller) return;
        // The box, in the scroller's visible area (its start may have scrolled out of view).
        double x0 = marqueeStart.X - scroller.HorizontalOffset, y0 = marqueeStart.Y - scroller.VerticalOffset;
        double x1 = marqueeNow.X - scroller.HorizontalOffset, y1 = marqueeNow.Y - scroller.VerticalOffset;
        var box = new Rect(new Point(Math.Min(x0, x1), Math.Min(y0, y1)), new Point(Math.Max(x0, x1), Math.Max(y0, y1)));
        var shown = new Rect(0, 0, scroller.ViewportWidth, scroller.ViewportHeight);
        var visible = box; visible.Intersect(shown);
        if (visible.IsEmpty) MarqueeBox.Width = MarqueeBox.Height = 0;
        else
        {
            var origin = scroller.TransformToVisual(MarqueeLayer).TransformPoint(new Point(0, 0));
            Canvas.SetLeft(MarqueeBox, origin.X + visible.X);
            Canvas.SetTop(MarqueeBox, origin.Y + visible.Y);
            MarqueeBox.Width = Math.Max(1, visible.Width);
            MarqueeBox.Height = Math.Max(1, visible.Height);
        }

        var hits = new HashSet<int>();
        if (list == FileList)
        {
            // Rows have one height, so the covered rows follow from the box's top and bottom, scrolled away or not.
            if (Marquee.RowRange(marqueeStart.Y, marqueeNow.Y, ListTop, ListRowHeight, rows.Count) is { } range)
                for (int i = range.First; i <= range.Last; i++)
                    if (!rows[i].IsNote) hits.Add(i);
        }
        else if (list.ItemsPanelRoot is { } panel)
        {
            // Tiles: test the ones on screen; ones the box covered before they scrolled away stay covered.
            foreach (var item in panel.Children.OfType<SelectorItem>())
            {
                int index = list.IndexFromContainer(item);
                if (index < 0) continue;
                var bounds = item.TransformToVisual(scroller).TransformBounds(new Rect(0, 0, item.ActualWidth, item.ActualHeight));
                var overlap = bounds; overlap.Intersect(box);
                if (!overlap.IsEmpty && overlap.Width > 0 && overlap.Height > 0) marqueeGridHits.Add(index); else marqueeGridHits.Remove(index);
            }
            hits.UnionWith(marqueeGridHits);
        }

        var target = Marquee.Apply(marqueeBefore, hits, marqueeToggle);
        var now = SelectedIndices(list);
        foreach (int i in now.Where(i => !target.Contains(i))) list.SelectedItems.Remove(rows[i]);
        foreach (int i in target.Where(i => !now.Contains(i) && i < rows.Count)) list.SelectedItems.Add(rows[i]);
    }

    private HashSet<int> SelectedIndices(ListViewBase list)
    {
        var index = new Dictionary<RowVm, int>(rows.Count);
        for (int i = 0; i < rows.Count; i++) index[rows[i]] = i;
        return list.SelectedItems.OfType<RowVm>().Select(vm => index.TryGetValue(vm, out int i) ? i : -1).Where(i => i >= 0).ToHashSet();
    }

    /// <summary>While the box is out, holding the pointer near the top or bottom edge scrolls the list.</summary>
    private DispatcherTimer CreateMarqueeScroller()
    {
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(30) };
        timer.Tick += (_, _) =>
        {
            if (!marqueeActive || marqueeScroller is not { } s) return;
            double y = marqueePointer.Y, step = 0;
            if (y < EdgeZone) step = -Math.Min(40, (EdgeZone - y) * 1.5 + 4);
            else if (y > s.ViewportHeight - EdgeZone) step = Math.Min(40, (y - s.ViewportHeight + EdgeZone) * 1.5 + 4);
            if (step == 0) return;
            double target = Math.Clamp(s.VerticalOffset + step, 0, s.ScrollableHeight);
            if (Math.Abs(target - s.VerticalOffset) < 0.5) return;
            s.ChangeView(null, target, null, disableAnimation: true);
            marqueeNow = new Point(marqueePointer.X + s.HorizontalOffset, marqueePointer.Y + target);
            UpdateMarquee();
        };
        return timer;
    }
}
