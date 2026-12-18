using System.Globalization;
using System.Numerics;
using Binder.Controls;
using Binder.Core.Formatting;
using Binder.Core.Places;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;

namespace Binder;

/// <summary>
/// This PC as a page of drive cards instead of a file list: a gauge per drive that fills as the page opens, a bar
/// across the top showing every drive side by side, and a line saying what the free space would hold. Click a card
/// to open the drive, the gauge to switch between used and free, the line to see another comparison.
/// </summary>
public sealed partial class MainWindow
{
    private bool drivesShown;
    private Grid? driveCards;
    private Button? driveFirstOpen;
    private readonly List<(Border Card, Border Segment)> driveLinks = [];

    private static FontFamily SemiBold => Font("UiFontSemiBold");

    private static Brush MoodBrush(DriveMood mood) => Res(mood switch
    {
        DriveMood.Roomy => "GaugeRoomy",
        DriveMood.Cozy => "GaugeCozy",
        DriveMood.Snug => "GaugeSnug",
        _ => "DangerBrush",
    });

    /// <summary>Called when a location is shown: This PC gets the page, every other place its list back.</summary>
    private void ShowDrivesPage(bool on)
    {
        drivesShown = on;
        SyncDrivesPage();
        if (on) BuildDrivesPage();
        else { DrivesPanel.Children.Clear(); driveLinks.Clear(); driveCards = null; driveFirstOpen = null; }
    }

    /// <summary>The page replaces the list and its column header (a view change must not bring them back).</summary>
    private void SyncDrivesPage()
    {
        DrivesHost.Visibility = drivesShown ? Visibility.Visible : Visibility.Collapsed;
        ListHost.Visibility = drivesShown ? Visibility.Collapsed : Visibility.Visible;
        if (drivesShown) ListHeaderHost.Visibility = Visibility.Collapsed;
    }

    private void BuildDrivesPage()
    {
        var culture = CultureInfo.CurrentCulture;
        var drives = DriveUsage.ReadAll();
        DrivesPanel.Children.Clear();
        driveLinks.Clear();
        driveFirstOpen = null;

        var heading = new StackPanel { Spacing = 2 };
        heading.Children.Add(new TextBlock { Text = "This PC", FontSize = 26, FontFamily = SemiBold, Foreground = Res("PrimaryText") });
        heading.Children.Add(new TextBlock { Text = DriveUsage.Summary(drives, culture), FontSize = 13, Foreground = Res("SecondaryText") });
        DrivesPanel.Children.Add(heading);
        if (drives.Count == 0) return;

        // Every drive side by side, as wide as its share of all the space; the coloured part is what's used.
        var bar = new Grid { Height = 16, ColumnSpacing = 4 };
        var segments = new List<Border>();
        foreach (var d in drives)
        {
            bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(d.Total, 1), GridUnitType.Star), MinWidth = 18 });
            var used = new Border { Background = MoodBrush(d.Mood), CornerRadius = new CornerRadius(8), HorizontalAlignment = HorizontalAlignment.Left };
            var segment = new Border { Background = Res("GaugeTrack"), CornerRadius = new CornerRadius(8), Child = used };
            double fraction = d.UsedFraction;
            segment.SizeChanged += (_, e) => used.Width = Math.Max(fraction > 0 ? 16 : 0, e.NewSize.Width * fraction);
            ToolTipService.SetToolTip(segment, $"{d.Title}: {d.FreeOfTotal(culture)}");
            Grid.SetColumn(segment, segments.Count);
            bar.Children.Add(segment);
            segments.Add(segment);
        }
        DrivesPanel.Children.Add(bar);

        driveCards = new Grid { ColumnSpacing = 16, RowSpacing = 16 };
        for (int i = 0; i < drives.Count; i++)
        {
            var card = DriveCard(drives[i], i, culture);
            driveCards.Children.Add(card);
            driveLinks.Add((card, segments[i]));
            // The bar and the cards point at each other: resting on one lights its partner.
            int index = i;
            card.PointerEntered += (_, _) => Spotlight(index);
            card.PointerExited += (_, _) => Spotlight(-1);
            segments[i].PointerEntered += (_, _) => Spotlight(index);
            segments[i].PointerExited += (_, _) => Spotlight(-1);
            string root = drives[i].Root;
            segments[i].Tapped += (_, _) => NavigateTo(root);
        }
        driveCards.SizeChanged += (_, e) => ArrangeDriveCards(e.NewSize.Width);
        DrivesPanel.Children.Add(driveCards);
        DrivesPanel.Children.Add(RecycleCard(culture));
        DrivesPanel.Children.Add(new TextBlock
        {
            Text = "Click a drive to open it, its ring to switch between used and free, and the line under it for another comparison.",
            FontSize = 12, Foreground = Res("SecondaryText"), TextWrapping = TextWrapping.Wrap,
        });
    }

    /// <summary>As many columns of cards as fit at about 380 px each.</summary>
    private void ArrangeDriveCards(double width)
    {
        if (driveCards is null || width <= 0) return;
        int columns = Math.Clamp((int)((width + 16) / 396), 1, Math.Max(1, driveCards.Children.Count));
        if (driveCards.ColumnDefinitions.Count != columns)
        {
            driveCards.ColumnDefinitions.Clear();
            for (int c = 0; c < columns; c++) driveCards.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            driveCards.RowDefinitions.Clear();
            for (int r = 0; r < (driveCards.Children.Count + columns - 1) / columns; r++) driveCards.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        }
        for (int i = 0; i < driveCards.Children.Count; i++)
        {
            Grid.SetColumn((FrameworkElement)driveCards.Children[i], i % columns);
            Grid.SetRow((FrameworkElement)driveCards.Children[i], i / columns);
        }
    }

    /// <summary>The pointed-at drive stands out: its card gets the accent edge and grows a touch, the others' bars dim.</summary>
    private void Spotlight(int index)
    {
        for (int i = 0; i < driveLinks.Count; i++)
        {
            var (card, segment) = driveLinks[i];
            bool lit = i == index;
            card.BorderBrush = Res(lit ? "AccentBrush" : "PopupBorder");
            card.Scale = new Vector3(lit ? 1.02f : 1f);
            segment.Opacity = index < 0 || lit ? 1 : 0.35;
        }
    }

    /// <summary>The Recycle Bin beside the drives: how much is in it, and what emptying it would give back.</summary>
    private Border RecycleCard(CultureInfo culture)
    {
        var badge = new Border
        {
            Width = 52, Height = 52, CornerRadius = new CornerRadius(26), Background = Res("SecondaryButton"), VerticalAlignment = VerticalAlignment.Center,
            Child = new FontIcon { Glyph = "\uE74D", FontSize = 22, Foreground = Res("AccentBrush") },
        };
        var title = new TextBlock { Text = "Recycle Bin", FontSize = 16, FontFamily = SemiBold, Foreground = Res("PrimaryText") };
        var detail = new TextBlock { Text = "Looking inside…", FontSize = 12, Foreground = Res("SecondaryText") };
        var text = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center, Children = { title, detail } };
        var empty = new Button
        {
            Content = "Empty", Height = 30, MinWidth = 84, CornerRadius = new CornerRadius(15), Padding = new Thickness(16, 0, 16, 0),
            BorderThickness = new Thickness(0), FontFamily = SemiBold, FontSize = 13, VerticalAlignment = VerticalAlignment.Center,
            Background = Res("SecondaryButton"), Foreground = Res("PrimaryText"), IsEnabled = false,
        };
        AutomationProperties.SetName(empty, "Empty Recycle Bin");
        empty.Click += (_, _) =>
        {
            // Windows asks before emptying; then the page shows what the drives got back.
            Binder.Core.Operations.RecycleBin.Empty(WinRT.Interop.WindowNative.GetWindowHandle(this));
            if (drivesShown) BuildDrivesPage();
        };

        var layout = new Grid { ColumnSpacing = 16 };
        layout.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        layout.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        layout.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(text, 1);
        Grid.SetColumn(empty, 2);
        layout.Children.Add(badge);
        layout.Children.Add(text);
        layout.Children.Add(empty);

        var card = new Border
        {
            Background = Res("CardBackground"), BorderBrush = Res("PopupBorder"), BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(16), Padding = new Thickness(20, 14, 16, 14), Child = layout,
        };
        card.PointerEntered += (_, _) => card.BorderBrush = Res("AccentBrush");
        card.PointerExited += (_, _) => card.BorderBrush = Res("PopupBorder");
        card.Tapped += (_, e) => { if (e.OriginalSource is not DependencyObject source || !IsInside(source, empty)) NavigateTo(Location.RecycleBin); };
        _ = Fill();
        return card;

        async Task Fill()
        {
            var (items, bytes) = await Task.Run(Binder.Core.Operations.RecycleBin.Usage);
            string size = SizeFormatter.FreeSpace(bytes, culture);
            detail.Text = items == 0 ? "Empty. Nothing waiting to be thrown out."
                : $"{items.ToString("N0", culture)} {(items == 1 ? "item" : "items")} · emptying it gives back {size}";
            empty.IsEnabled = items > 0;
        }
    }

    private Border DriveCard(DriveUsage drive, int index, CultureInfo culture)
    {
        var mood = MoodBrush(drive.Mood);
        string percent = (drive.UsedFraction * 100).ToString("0", culture) + "%";
        string free = SizeFormatter.FreeSpace(drive.Free, culture);

        var ring = new RingGauge(104)
        {
            Track = Res("GaugeTrack"), Fill = mood, TextBrush = Res("PrimaryText"), SubtextBrush = Res("SecondaryText"),
            Text = percent, Subtext = "used", VerticalAlignment = VerticalAlignment.Center,
        };
        ring.AnimateTo(drive.UsedFraction, TimeSpan.FromMilliseconds(120 + index * 110));
        ToolTipService.SetToolTip(ring, "Click to switch between used and free");
        bool showFree = false;
        ring.Tapped += (_, e) =>
        {
            e.Handled = true; // the card behind would open the drive
            showFree = !showFree;
            // Free is the other part of the ring: the arc sweeps over to it.
            ring.Text = showFree ? (100 - drive.UsedFraction * 100).ToString("0", culture) + "%" : percent;
            ring.Subtext = showFree ? "free" : "used";
            ring.AnimateTo(showFree ? 1 - drive.UsedFraction : drive.UsedFraction, default, 450);
        };

        var title = new TextBlock { Text = drive.Title, FontSize = 16, FontFamily = SemiBold, Foreground = Res("PrimaryText"), TextTrimming = TextTrimming.CharacterEllipsis };
        var kind = new TextBlock { Text = string.IsNullOrEmpty(drive.Format) ? drive.Kind : $"{drive.Kind} · {drive.Format}", FontSize = 12, Foreground = Res("SecondaryText") };
        var freeLine = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Margin = new Thickness(0, 8, 0, 0) };
        freeLine.Children.Add(new TextBlock { Text = free, FontSize = 22, FontFamily = SemiBold, Foreground = mood });
        freeLine.Children.Add(new TextBlock { Text = "free", FontSize = 13, Foreground = Res("SecondaryText"), VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 4) });
        var moodLine = new TextBlock { Text = $"of {SizeFormatter.FreeSpace(drive.Total, culture)} · {DriveUsage.MoodLine(drive.Mood)}", FontSize = 12, Foreground = Res("SecondaryText"), TextWrapping = TextWrapping.Wrap };

        // What the free space would hold: each click shows the next comparison.
        var facts = DriveUsage.Equivalents(drive.Free, culture);
        int fact = 0;
        var factText = new TextBlock { Text = facts[0], FontSize = 12, Foreground = Res("PrimaryText"), TextWrapping = TextWrapping.Wrap };
        var factPill = new Border
        {
            Background = Res("SecondaryButton"), CornerRadius = new CornerRadius(11), Padding = new Thickness(10, 3, 10, 4),
            HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 8, 0, 0), Child = factText,
        };
        if (facts.Count > 1)
        {
            ToolTipService.SetToolTip(factPill, "Click for another comparison");
            factPill.Tapped += (_, e) => { e.Handled = true; fact = (fact + 1) % facts.Count; factText.Text = facts[fact]; };
        }

        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { title, kind, freeLine, moodLine, factPill } };

        // For the keyboard (and screen readers): the card itself is a pointer target, this is the real button.
        var open = new Button
        {
            Content = new FontIcon { Glyph = "", FontSize = 12 }, Width = 30, Height = 30, Padding = new Thickness(0),
            CornerRadius = new CornerRadius(15), VerticalAlignment = VerticalAlignment.Top, HorizontalAlignment = HorizontalAlignment.Right,
            Background = Res("SecondaryButton"), BorderThickness = new Thickness(0),
        };
        AutomationProperties.SetName(open, $"Open {drive.Title}");
        ToolTipService.SetToolTip(open, "Open");
        open.Click += (_, _) => NavigateTo(drive.Root);

        // External disks, sticks, discs and mounted images: an Eject button beside Open (as in the sidebar).
        Button? eject = null;
        if (drive.Ejectable)
        {
            eject = new Button
            {
                Content = new FontIcon { Glyph = "\uF847", FontSize = 12 }, Width = 30, Height = 30, Padding = new Thickness(0),
                CornerRadius = new CornerRadius(15), Background = Res("SecondaryButton"), BorderThickness = new Thickness(0),
            };
            AutomationProperties.SetName(eject, $"Eject {drive.Title}");
            ToolTipService.SetToolTip(eject, "Eject");
            eject.Click += (_, _) => _ = EjectAsync(drive.Root, drive.Title);
        }
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Top, HorizontalAlignment = HorizontalAlignment.Right };
        if (eject is not null) buttons.Children.Add(eject);
        buttons.Children.Add(open);

        var layout = new Grid { ColumnSpacing = 18 };
        layout.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        layout.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        Grid.SetColumn(text, 1);
        Grid.SetColumn(buttons, 1); // over the text column's corner: only the title makes room for them
        title.Margin = new Thickness(0, 0, eject is null ? 38 : 74, 0);
        driveFirstOpen ??= open;
        layout.Children.Add(ring);
        layout.Children.Add(text);
        layout.Children.Add(buttons);

        var card = new Border
        {
            Background = Res("CardBackground"), BorderBrush = Res("PopupBorder"), BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(16), Padding = new Thickness(20, 18, 16, 18), Child = layout,
            ScaleTransition = new Vector3Transition { Duration = TimeSpan.FromMilliseconds(140) },
        };
        card.SizeChanged += (_, e) => card.CenterPoint = new Vector3((float)e.NewSize.Width / 2, (float)e.NewSize.Height / 2, 0);
        card.Tapped += (_, e) => { if (!IsInside(e.OriginalSource as DependencyObject, buttons)) NavigateTo(drive.Root); }; // the buttons act themselves
        card.RightTapped += (_, e) =>
        {
            e.Handled = true;
            var menu = NewMenu();
            Add(menu, "Open", "", () => NavigateTo(drive.Root));
            Add(menu, "Open in New Tab", "", () => OpenTab(drive.Root));
            Add(menu, "Open in New Window", "", () => App.Current.OpenWindow(drive.Root));
            if (drive.Ejectable)
            {
                menu.Items.Add(new MenuFlyoutSeparator());
                Add(menu, "Eject", "\uF847", () => _ = EjectAsync(drive.Root, drive.Title));
            }
            menu.Items.Add(new MenuFlyoutSeparator());
            Add(menu, "Copy Path", "", () => CopyText(drive.Root));
            Add(menu, "Properties", "", () => ShowProperties(drive.Root));
            menu.Items.Add(new MenuFlyoutSeparator());
            Add(menu, "More options", "", () => ShowNativeMenu([drive.Root]));
            menu.ShowAt(card, new FlyoutShowOptions { Position = e.GetPosition(card) });
        };
        return card;
    }
}
