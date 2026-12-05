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

            var buttons = new ComboBox { Header = "Window buttons", ItemsSource = new[] { "Left", "Right", "Windows style" }, SelectedIndex = (int)settings.WindowButtons, MinWidth = 200 };
            buttons.SelectionChanged += (_, _) => ApplyWindowButtonsPosition((WindowButtonsPosition)buttons.SelectedIndex);
            panel.Children.Add(buttons);

            var swatches = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            foreach (var (name, hex) in Accents)
            {
                var color = ParseHex(hex);
                var swatch = new Button
                {
                    Width = 26, Height = 26, Padding = new Thickness(0), CornerRadius = new CornerRadius(13),
                    Background = new SolidColorBrush(color),
                    BorderBrush = (Brush)Application.Current.Resources["PrimaryText"], // visible in light and dark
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

            ContentDialog? dialogRef = null;
            var theme = new ComboBox { Header = "Appearance", ItemsSource = new[] { "Dark", "Light", "System" }, SelectedIndex = (int)settings.Theme, MinWidth = 200 };
            theme.SelectionChanged += (_, _) =>
            {
                settings.Theme = (ThemeChoice)theme.SelectedIndex;
                SaveSettings();
                App.Current.ApplyTheme();
                if (dialogRef is not null) dialogRef.RequestedTheme = Root.ActualTheme;
            };
            panel.Children.Add(theme);

            var reduce = new ToggleSwitch { Header = "Reduce transparency", IsOn = settings.ReduceTransparency };
            var windowClear = TransparencySlider("Window transparency", settings.WindowTransparency, v => settings.WindowTransparency = v);
            var sidebarClear = TransparencySlider("Sidebar transparency", settings.SidebarTransparency, v => settings.SidebarTransparency = v);
            void SyncTransparencyControls() => windowClear.IsEnabled = sidebarClear.IsEnabled = !settings.ReduceTransparency;
            reduce.Toggled += (_, _) =>
            {
                settings.ReduceTransparency = reduce.IsOn;
                SaveSettings();
                App.Current.ApplyTheme();
                SyncTransparencyControls();
            };
            SyncTransparencyControls();
            panel.Children.Add(new StackPanel { Spacing = 4, Children = { reduce, windowClear, sidebarClear } });

            var menubar = new ToggleSwitch { Header = "Show Binder's menus in Hisashi's menubar", IsOn = settings.HisashiMenubar };
            menubar.Toggled += (_, _) => { App.Current.SetMenubarEnabled(menubar.IsOn); SaveSettings(); };
            panel.Children.Add(menubar);

            var terminal = new ComboBox
            {
                Header = "Open in Terminal uses", MinWidth = 220,
                ItemsSource = Enum.GetValues<Binder.Core.Shell.TerminalChoice>().Select(Binder.Core.Shell.Terminal.Title).ToList(),
                SelectedIndex = (int)settings.Terminal,
            };
            var terminalCommand = new TextBox
            {
                Header = "Custom command ({path} is the folder, passed as one argument)", Text = settings.TerminalCommand ?? "",
                PlaceholderText = "\"C:\\Tools\\alacritty.exe\" --working-directory {path}",
                Visibility = settings.Terminal == Binder.Core.Shell.TerminalChoice.Custom ? Visibility.Visible : Visibility.Collapsed,
            };
            // Checked as you type: the same rules Open in Terminal applies (see Binder.Core.Shell.Terminal).
            var terminalCheck = new TextBlock
            {
                FontSize = 12, TextWrapping = TextWrapping.Wrap, Foreground = (Brush)Application.Current.Resources["SecondaryText"],
                Visibility = terminalCommand.Visibility,
            };
            void CheckTerminal()
            {
                terminalCheck.Visibility = terminalCommand.Visibility;
                if (string.IsNullOrWhiteSpace(terminalCommand.Text)) { terminalCheck.Text = "Empty: Windows Terminal is used. The program always starts in the folder, which is also in the BINDER_PATH variable."; return; }
                terminalCheck.Text = Binder.Core.Shell.Terminal.TryCommand(Binder.Core.Shell.TerminalChoice.Custom, terminalCommand.Text, @"C:\Example Folder", out _, out var problem)
                    ? "OK. The program starts in the folder, which is also in the BINDER_PATH variable (use that inside shell code)."
                    : "⚠ " + problem;
            }
            CheckTerminal();
            terminalCommand.TextChanged += (_, _) => CheckTerminal();
            terminal.SelectionChanged += (_, _) =>
            {
                settings.Terminal = (Binder.Core.Shell.TerminalChoice)terminal.SelectedIndex;
                terminalCommand.Visibility = settings.Terminal == Binder.Core.Shell.TerminalChoice.Custom ? Visibility.Visible : Visibility.Collapsed;
                CheckTerminal();
                SaveSettings();
            };
            terminalCommand.LostFocus += (_, _) => { settings.TerminalCommand = terminalCommand.Text; SaveSettings(); };
            terminalCommand.TextChanged += (_, _) => settings.TerminalCommand = terminalCommand.Text;
            panel.Children.Add(new StackPanel { Spacing = 6, Children = { terminal, terminalCommand, terminalCheck } });

            var hidden = new ToggleSwitch { Header = "Show hidden files", IsOn = settings.ShowHidden };
            hidden.Toggled += (_, _) => SetShowHidden(hidden.IsOn);
            panel.Children.Add(hidden);

            var view = new ComboBox { Header = "Default view", ItemsSource = Enum.GetNames<ViewMode>(), SelectedIndex = (int)settings.View, MinWidth = 200 };
            view.SelectionChanged += (_, _) =>
            {
                // The default for folders that don't have their own view yet.
                settings.View = (ViewMode)view.SelectedIndex;
                SaveSettings();
                if (tree.Folder is { } shown && !settings.HasOwnView(shown)) ApplyView(settings.View, save: false);
            };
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
                RequestedTheme = Root.ActualTheme,
            };
            dialogRef = dialog;
            await dialog.ShowAsync();
            SaveSettings(); // e.g. a custom terminal command still being typed
        }
        finally { settingsOpen = false; }
    }

    /// <summary>A 0–100 % slider for a 0–1 setting; applies live, saves when the drag ends.</summary>
    private Slider TransparencySlider(string header, double value, Action<double> set)
    {
        var slider = new Slider { Header = header, Minimum = 0, Maximum = 100, StepFrequency = 1, Value = Math.Round(value * 100), MinWidth = 260 };
        var save = DispatcherQueue.CreateTimer();
        save.Interval = TimeSpan.FromMilliseconds(400);
        save.IsRepeating = false;
        save.Tick += (_, _) => SaveSettings();
        slider.ValueChanged += (_, e) =>
        {
            set(e.NewValue / 100);
            App.Current.ApplyTheme();
            save.Stop(); save.Start();
        };
        return slider;
    }

    private static Windows.UI.Color ParseHex(string hex)
    {
        uint rgb = uint.Parse(hex[1..], System.Globalization.NumberStyles.HexNumber);
        return Windows.UI.Color.FromArgb(255, (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
    }
}
