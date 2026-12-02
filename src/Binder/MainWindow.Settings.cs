using Binder.Core.Polish;
using Binder.Core.Settings;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace Binder;

/// <summary>Settings… (⋯ menu, Ctrl+,): window buttons, accent, hidden files, default view, and default-file-manager mode.</summary>
public sealed partial class MainWindow
{
    private static readonly (string Name, string Hex)[] Accents =
    [
        ("Magenta", "#B8327A"), ("Blue", "#0A84FF"), ("Purple", "#BF5AF2"), ("Pink", "#FF375F"),
        ("Orange", "#FF9F0A"), ("Green", "#30D158"), ("Graphite", "#8E8E93"),
    ];

    private bool settingsOpen;

    private void SettingsClick(object sender, RoutedEventArgs e) => _ = ShowSettingsAsync();

    internal async Task ShowSettingsAsync()
    {
        if (settingsOpen) return;
        settingsOpen = true;
        try
        {
            var manager = new DefaultFileManager();
            var panel = new StackPanel { Spacing = 16, MinWidth = 420 };

            var buttons = new ComboBox { Header = "Window buttons", ItemsSource = new[] { "Left", "Right" }, SelectedIndex = settings.WindowButtons == WindowButtonsPosition.Left ? 0 : 1, MinWidth = 200 };
            buttons.SelectionChanged += (_, _) => ApplyWindowButtonsPosition(buttons.SelectedIndex == 0 ? WindowButtonsPosition.Left : WindowButtonsPosition.Right);
            panel.Children.Add(buttons);

            var swatches = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            foreach (var (name, hex) in Accents)
            {
                var color = ParseHex(hex);
                var swatch = new Button
                {
                    Width = 26, Height = 26, Padding = new Thickness(0), CornerRadius = new CornerRadius(13),
                    Background = new SolidColorBrush(color),
                    BorderBrush = new SolidColorBrush(Microsoft.UI.Colors.White),
                    BorderThickness = new Thickness(string.Equals(settings.Accent, hex, StringComparison.OrdinalIgnoreCase) ? 2 : 0),
                };
                ToolTipService.SetToolTip(swatch, name);
                swatch.Click += (_, _) =>
                {
                    settings.Accent = hex;
                    ApplyAccent(hex);
                    SaveSettings();
                    foreach (var b in swatches.Children.OfType<Button>()) b.BorderThickness = new Thickness(b == swatch ? 2 : 0);
                };
                swatches.Children.Add(swatch);
            }
            panel.Children.Add(new StackPanel { Spacing = 6, Children = { new TextBlock { Text = "Accent colour" }, swatches } });

            var hidden = new ToggleSwitch { Header = "Show hidden files", IsOn = settings.ShowHidden };
            hidden.Toggled += (_, _) => SetShowHidden(hidden.IsOn);
            panel.Children.Add(hidden);

            var view = new ComboBox { Header = "Default view", ItemsSource = Enum.GetNames<ViewMode>(), SelectedIndex = (int)settings.View, MinWidth = 200 };
            view.SelectionChanged += (_, _) => ApplyView((ViewMode)view.SelectedIndex, save: true);
            panel.Children.Add(view);

            var takeover = new ToggleSwitch { Header = "Open folders with Binder (replace File Explorer)", IsOn = manager.IsEnabled };
            var takeoverNote = new TextBlock
            {
                Text = "Folders, drives and Win+E open in Binder, and Binder starts quietly at sign-in with a tray icon. "
                     + "Only your user's settings change; turning this off (or Restore Explorer) puts File Explorer back exactly as it was.",
                TextWrapping = TextWrapping.Wrap, FontSize = 12, Foreground = (Brush)Application.Current.Resources["SecondaryText"],
            };
            var restore = new Button { Content = "Restore Explorer" };
            takeover.Toggled += (_, _) =>
            {
                try
                {
                    if (takeover.IsOn) manager.Enable(Environment.ProcessPath!);
                    else manager.Restore();
                    App.Current.SetBackgroundMode(takeover.IsOn);
                }
                catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
                {
                    ShowBanner("Couldn't change the default file manager: " + ex.Message);
                }
            };
            restore.Click += (_, _) =>
            {
                manager.Restore();
                takeover.IsOn = false;
                ShowBanner("File Explorer is the default again.");
            };
            panel.Children.Add(new StackPanel { Spacing = 6, Children = { takeover, takeoverNote, restore } });

            var dialog = new ContentDialog
            {
                XamlRoot = Root.XamlRoot,
                Title = "Settings",
                Content = new ScrollViewer { Content = panel, MaxHeight = 520 },
                CloseButtonText = "Done",
                RequestedTheme = ElementTheme.Dark,
            };
            await dialog.ShowAsync();
        }
        finally { settingsOpen = false; }
    }

    private static Windows.UI.Color ParseHex(string hex)
    {
        uint rgb = uint.Parse(hex[1..], System.Globalization.NumberStyles.HexNumber);
        return Windows.UI.Color.FromArgb(255, (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
    }
}
