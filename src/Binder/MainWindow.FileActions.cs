using Binder.Core.Operations;
using Binder.Core.Places;
using Binder.Core.Polish;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace Binder;

/// <summary>Compress as ZIP/7z/tar.gz, Quick Actions (rotate, PDF), and Rename N Items.</summary>
public sealed partial class MainWindow
{
    private MenuFlyoutSubItem CompressMenu()
    {
        var menu = new MenuFlyoutSubItem { Text = "Compress", Icon = Glyph("") };
        menu.Items.Add(Item("ZIP Archive", null, () => Fire(() => CompressSelectionAsync())));
        if (Archives.CanCreate(ArchiveFormat.SevenZip))
            menu.Items.Add(Item("7z Archive", null, () => Fire(() => SelectedPaths() is { Count: > 0 } p ? operations.CompressAsAsync(p, ArchiveFormat.SevenZip) : Task.CompletedTask)));
        menu.Items.Add(Item("tar.gz Archive", null, () => Fire(() => SelectedPaths() is { Count: > 0 } p ? operations.CompressAsAsync(p, ArchiveFormat.TarGz) : Task.CompletedTask)));
        return menu;
    }

    /// <summary>Finder's Quick Actions for pictures: rotate them, or make one PDF from them. Null when none apply.</summary>
    private MenuFlyoutSubItem? QuickActionsMenu(IReadOnlyList<string> paths)
    {
        if (paths.Count == 0 || CurrentKind is not (LocationKind.Folder or LocationKind.Search or LocationKind.Recents or LocationKind.Tag)) return null;
        bool allRotatable = paths.All(ImageTools.CanRotate);
        if (!allRotatable) return null;
        var menu = new MenuFlyoutSubItem { Text = "Quick Actions", Icon = Glyph("") };
        var list = paths.ToList();
        menu.Items.Add(Item("Rotate Left", "", () => Fire(() => operations.RotateAsync(list, clockwise: false))));
        menu.Items.Add(Item("Rotate Right", "", () => Fire(() => operations.RotateAsync(list, clockwise: true))));
        if (CurrentKind == LocationKind.Folder)
            menu.Items.Add(Item("Create PDF", "", () => Fire(() => operations.MakePdfAsync(list))));
        return menu;
    }

    /// <summary>Rename N Items: replace text, add text, or number the items; the new names are previewed and checked first.</summary>
    private async Task BatchRenameAsync(IReadOnlyList<string> paths)
    {
        if (paths.Count < 2) return;
        var kind = new ComboBox { ItemsSource = new[] { "Replace Text", "Add Text", "Format" }, SelectedIndex = 0, MinWidth = 160 };
        var find = new TextBox { Header = "Find", MinWidth = 300 };
        var replace = new TextBox { Header = "Replace with", MinWidth = 300 };
        var matchCase = new CheckBox { Content = "Match case" };
        var addText = new TextBox { Header = "Text", MinWidth = 300 };
        var where = new ComboBox { Header = "Where", ItemsSource = new[] { "before name", "after name" }, SelectedIndex = 1, MinWidth = 160 };
        var baseName = new TextBox { Header = "Name", Text = "File", MinWidth = 300 };
        var start = new NumberBox { Header = "Start numbers at", Value = 1, Minimum = 0, SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Inline, MinWidth = 160 };
        var position = new ComboBox { Header = "Number", ItemsSource = new[] { "after name", "before name" }, SelectedIndex = 0, MinWidth = 160 };
        var preview = new StackPanel { Spacing = 2 };
        var replacePanel = new StackPanel { Spacing = 8, Children = { find, replace, matchCase } };
        var addPanel = new StackPanel { Spacing = 8, Children = { addText, where } };
        var formatPanel = new StackPanel { Spacing = 8, Children = { baseName, start, position } };
        var dialog = new ContentDialog
        {
            XamlRoot = Root.XamlRoot,
            Title = $"Rename {paths.Count} Items",
            Content = new ScrollViewer
            {
                MaxHeight = 520,
                Content = new StackPanel { Spacing = 12, MinWidth = 380, Children = { kind, replacePanel, addPanel, formatPanel, preview } },
            },
            PrimaryButtonText = "Rename",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Primary,
            RequestedTheme = Root.ActualTheme,
        };

        IReadOnlyList<RenamePlanItem> plan = [];
        void Update()
        {
            replacePanel.Visibility = kind.SelectedIndex == 0 ? Visibility.Visible : Visibility.Collapsed;
            addPanel.Visibility = kind.SelectedIndex == 1 ? Visibility.Visible : Visibility.Collapsed;
            formatPanel.Visibility = kind.SelectedIndex == 2 ? Visibility.Visible : Visibility.Collapsed;
            RenameRule rule = kind.SelectedIndex switch
            {
                0 => new ReplaceText(find.Text, replace.Text, matchCase.IsChecked == true),
                1 => new AddText(addText.Text, where.SelectedIndex == 1),
                _ => new Format(baseName.Text, double.IsNaN(start.Value) ? 1 : (int)start.Value, position.SelectedIndex == 0),
            };
            plan = BatchRename.Plan(paths, rule, Path.Exists, Directory.Exists);
            int changes = plan.Count(p => p.Problem is null && p.NewName != p.OldName);
            int problems = plan.Count(p => p.Problem is not null);
            preview.Children.Clear();
            preview.Children.Add(new TextBlock
            {
                Text = problems > 0 ? $"{changes} will be renamed; {problems} can't be: {plan.First(p => p.Problem is not null).Problem}" : $"{changes} will be renamed.",
                FontSize = 12, TextWrapping = TextWrapping.Wrap,
                Foreground = (Brush)Application.Current.Resources[problems > 0 ? "PrimaryText" : "SecondaryText"],
            });
            foreach (var p in plan.Where(p => p.NewName != p.OldName).Take(6))
                preview.Children.Add(new TextBlock { Text = $"{p.OldName}  →  {p.NewName}", FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis });
            dialog.IsPrimaryButtonEnabled = changes > 0;
        }
        foreach (var box in new[] { find, replace, addText, baseName }) box.TextChanged += (_, _) => Update();
        foreach (var combo in new[] { kind, where, position }) combo.SelectionChanged += (_, _) => Update();
        matchCase.Click += (_, _) => Update();
        start.ValueChanged += (_, _) => Update();
        Update();

        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
        await operations.BatchRenameAsync(plan);
    }
}
