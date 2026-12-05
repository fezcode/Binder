using Binder.Core.Model;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Binder;

/// <summary>Select by pattern and Calculate All Sizes.</summary>
public sealed partial class MainWindow
{
    private void SelectByPatternClick(object sender, RoutedEventArgs e) => _ = SelectByPatternAsync();

    /// <summary>Selects items whose names match wildcards ("*.jpg; *.png"), adding to the selection.</summary>
    private async Task SelectByPatternAsync()
    {
        var box = new TextBox { PlaceholderText = "*.jpg; report*", Text = lastPattern, MinWidth = 320 };
        var dialog = new ContentDialog
        {
            XamlRoot = Root.XamlRoot,
            Title = "Select by Pattern",
            Content = new StackPanel
            {
                Spacing = 8,
                Children =
                {
                    box,
                    new TextBlock { Text = "* matches any characters, ? one character. Separate patterns with ; or ,", FontSize = 12, TextWrapping = TextWrapping.Wrap, Foreground = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["SecondaryText"] },
                },
            },
            PrimaryButtonText = "Select",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Primary,
            RequestedTheme = Root.ActualTheme,
        };
        box.Loaded += (_, _) => { box.Focus(FocusState.Programmatic); box.SelectAll(); };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
        lastPattern = box.Text;
        var list = ActiveList;
        int matched = 0;
        foreach (var vm in rows.Where(r => !r.IsNote && SelectionPattern.Matches(r.Entry.Name, lastPattern)))
        {
            if (!list.SelectedItems.Contains(vm)) list.SelectedItems.Add(vm);
            matched++;
        }
        if (matched == 0) ShowBanner($"Nothing here matches “{lastPattern}”.");
    }

    private string lastPattern = "";
}
