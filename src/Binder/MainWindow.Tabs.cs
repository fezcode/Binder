using Binder.Core.Model;
using Binder.Core.Places;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace Binder;

/// <summary>Tabs: each owns its back/forward history. The strip shows once there are two or more.</summary>
public sealed partial class MainWindow
{
    private sealed class TabState(NavigationHistory history)
    {
        public NavigationHistory History { get; } = history;
    }

    private readonly List<TabState> tabs = [];
    private int activeTab;

    private void EnsureFirstTab()
    {
        if (tabs.Count == 0) tabs.Add(new TabState(history));
    }

    /// <summary>Opens <paramref name="location"/> in a new tab and switches to it.</summary>
    internal void OpenTab(string location)
    {
        EnsureFirstTab();
        var tab = new TabState(new NavigationHistory());
        tabs.Insert(activeTab + 1, tab);
        SwitchTab(activeTab + 1, navigateTo: location);
    }

    private void CloseTab(int index)
    {
        if (tabs.Count <= 1 || index < 0 || index >= tabs.Count) return;
        tabs.RemoveAt(index);
        int next = index < activeTab || activeTab >= tabs.Count ? Math.Max(0, activeTab - 1) : activeTab;
        if (index == activeTab) SwitchTab(Math.Min(index, tabs.Count - 1));
        else { activeTab = next; RenderTabs(); }
    }

    private void SwitchTab(int index, string? navigateTo = null)
    {
        EnsureFirstTab();
        if (index < 0 || index >= tabs.Count) return; // a stale click on a tab that was just closed
        activeTab = index;
        history = tabs[index].History;
        if (navigateTo is not null) NavigateTo(navigateTo);
        else if (history.Current is { } current) NavigateTo(current, addToHistory: false);
        RenderTabs();
    }

    private void CycleTab(int delta)
    {
        if (tabs.Count < 2) return;
        SwitchTab(((activeTab + delta) % tabs.Count + tabs.Count) % tabs.Count);
    }

    private void NewTabClick(object sender, RoutedEventArgs e) => OpenTab(tree.Folder ?? Binder.Core.Shell.KnownFolders.Home);

    /// <summary>Redraws the strip (called after navigation too, so titles follow the folder).</summary>
    private void RenderTabs()
    {
        TabStripHost.Visibility = tabs.Count >= 2 ? Visibility.Visible : Visibility.Collapsed;
        if (tabs.Count < 2) return;
        TabStrip.Children.Clear();
        TabStrip.ColumnDefinitions.Clear();
        var secondary = (Brush)Application.Current.Resources["SecondaryText"];
        for (int i = 0; i < tabs.Count; i++)
        {
            TabStrip.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            int index = i;
            string title = tabs[i].History.Current is { } loc ? Location.Title(loc) : "";
            if (title.Length == 0 && tabs[i].History.Current is { } path) title = path;
            var close = new Button
            {
                Style = (Style)Application.Current.Resources["GhostButton"],
                Width = 20, Height = 20, Padding = new Thickness(0), CornerRadius = new CornerRadius(10),
                Content = new FontIcon { Glyph = "", FontSize = 9, FontFamily = (FontFamily)Application.Current.Resources["IconFont"] },
            };
            close.Click += (_, _) => CloseTab(index);
            ToolTipService.SetToolTip(close, "Close Tab (Ctrl+W)");
            var label = new TextBlock { Text = title, FontSize = 12.5, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, HorizontalAlignment = HorizontalAlignment.Center, Foreground = i == activeTab ? (Brush)Application.Current.Resources["PrimaryText"] : secondary };
            var content = new Grid { ColumnDefinitions = { new ColumnDefinition { Width = GridLength.Auto }, new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) } } };
            content.Children.Add(close);
            Grid.SetColumn(label, 1);
            content.Children.Add(label);
            var tab = new Border
            {
                Height = 28,
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(4, 0, 24, 0),
                Background = i == activeTab ? (Brush)Application.Current.Resources["PillBackground"] : (Brush)Application.Current.Resources["TransparentBrush"],
                BorderBrush = i == activeTab ? (Brush)Application.Current.Resources["PillBorder"] : (Brush)Application.Current.Resources["TransparentBrush"],
                BorderThickness = new Thickness(1),
                Child = content,
            };
            // The close button's click also bubbles up here as a tap, after CloseTab has already removed this tab.
            tab.Tapped += (_, e) => { if (!IsInside(e.OriginalSource as DependencyObject, close) && index != activeTab) SwitchTab(index); };
            tab.PointerPressed += (_, e) =>
            {
                if (e.GetCurrentPoint(tab).Properties.IsMiddleButtonPressed) { CloseTab(index); e.Handled = true; }
            };
            ToolTipService.SetToolTip(tab, tabs[i].History.Current);
            Grid.SetColumn(tab, i);
            TabStrip.Children.Add(tab);
        }
    }

    private static bool IsInside(DependencyObject? element, DependencyObject container)
    {
        for (var e = element; e is not null; e = VisualTreeHelper.GetParent(e))
            if (e == container) return true;
        return false;
    }

    /// <summary>Middle-click on a folder row opens it in a new tab.</summary>
    private bool MiddleClickOpensTab(object? source)
    {
        if (source is FrameworkElement { DataContext: RowVm { IsNote: false, Entry.IsFolder: true } vm })
        {
            OpenTab(vm.Entry.Path);
            return true;
        }
        return false;
    }
}
