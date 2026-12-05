using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;

namespace Binder;

/// <summary>Screen reader names for buttons that only show an icon: their tooltip text, up to the first full stop.</summary>
public sealed partial class MainWindow
{
    private void ConfigureAccessibility() => Root.Loaded += (_, _) => NameIconButtons(Root);

    private static void NameIconButtons(DependencyObject parent)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is ButtonBase button && string.IsNullOrEmpty(AutomationProperties.GetName(button)) && button.Content is not string)
            {
                // Visible text first (e.g. a label inside a panel), otherwise the tooltip.
                if (FirstText(button.Content as DependencyObject) is { } text) AutomationProperties.SetName(button, text);
                else if (ToolTipService.GetToolTip(button) is string tip)
                {
                    int stop = tip.IndexOf(". ", StringComparison.Ordinal);
                    AutomationProperties.SetName(button, stop > 0 ? tip[..stop] : tip);
                }
            }
            NameIconButtons(child);
        }
    }

    private static string? FirstText(DependencyObject? content) => content switch
    {
        null => null,
        TextBlock { Text.Length: > 0 } t => t.Text,
        Panel p => p.Children.Select(c => FirstText(c)).FirstOrDefault(s => s is not null),
        Border b => FirstText(b.Child),
        _ => null,
    };
}
