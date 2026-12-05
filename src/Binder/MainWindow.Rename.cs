using Binder.Core.Places;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;

namespace Binder;

/// <summary>Inline rename: F2, the context menu, a slow second click on a selected name, or a new item.</summary>
public sealed partial class MainWindow
{
    private RowVm? renaming;
    private bool renameCommitting;
    private DispatcherTimer? slowClick;
    private RowVm? slowClickRow;

    private void BeginRename(RowVm vm)
    {
        if (vm.IsNote || !CanModifySelection("Rename")) return;
        StopPreviewPlayer();
        if (renaming is not null && renaming != vm) renaming.IsRenaming = false;
        ActiveList.SelectedItem = vm;
        ActiveList.ScrollIntoView(vm);
        renaming = vm;
        vm.IsRenaming = true; // RenameBoxLoaded focuses the box once it is visible
    }

    private void BeginRenameSelection()
    {
        var selected = rows.Where(r => r.IsSelected && !r.IsNote).ToList();
        if (selected is [var one]) BeginRename(one);
        else if (selected.Count > 1 && CurrentKind == LocationKind.Folder) _ = BatchRenameAsync(selected.Select(r => r.Entry.Path).ToList());
    }

    private void RenameBoxLoaded(object sender, RoutedEventArgs e)
    {
        var box = (TextBox)sender;
        box.RegisterPropertyChangedCallback(UIElement.VisibilityProperty, (_, _) => PrepareRenameBox(box));
        PrepareRenameBox(box);
    }

    private void PrepareRenameBox(TextBox box)
    {
        if (box.Visibility != Visibility.Visible || box.DataContext is not RowVm vm || !vm.IsRenaming) return;
        string name = vm.Entry.Name;
        box.Text = name;
        // Select the name without its extension, as Explorer does (whole name for folders).
        int stem = vm.Entry.IsFolder ? name.Length : (Path.GetExtension(name) is { Length: > 0 } ext && ext.Length < name.Length ? name.Length - ext.Length : name.Length);
        DispatcherQueue.TryEnqueue(() =>
        {
            box.Focus(FocusState.Programmatic);
            box.Select(0, stem);
        });
    }

    private async void RenameKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Enter) { e.Handled = true; await CommitRenameAsync((TextBox)sender); }
        else if (e.Key == VirtualKey.Escape) { e.Handled = true; CancelRename(); }
    }

    private async void RenameLostFocus(object sender, RoutedEventArgs e) => await CommitRenameAsync((TextBox)sender);

    private void CancelRename()
    {
        if (renaming is { } vm) vm.IsRenaming = false;
        renaming = null;
        ActiveList.Focus(FocusState.Programmatic);
    }

    private async Task CommitRenameAsync(TextBox box)
    {
        if (renameCommitting || box.DataContext is not RowVm vm || !vm.IsRenaming) return;
        renameCommitting = true;
        try
        {
            string newName = box.Text.Trim();
            vm.IsRenaming = false;
            renaming = null;
            if (newName.Length > 0 && newName != vm.Entry.Name) await operations.RenameAsync(vm.Entry.Path, newName);
            ActiveList.Focus(FocusState.Programmatic);
        }
        finally { renameCommitting = false; }
    }

    /// <summary>A second, unhurried click on an already-selected name starts rename (not a double-click).</summary>
    private RowVm? pressedOnlySelected;

    private void NamePointerPressed(object sender, PointerRoutedEventArgs e) =>
        pressedOnlySelected = ((FrameworkElement)sender).DataContext is RowVm { IsSelected: true } vm && rows.Count(r => r.IsSelected) == 1 ? vm : null;

    private void NameTapped(object sender, TappedRoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is not RowVm vm || vm.IsNote || CurrentKind is not (LocationKind.Folder or LocationKind.Search or LocationKind.Recents or LocationKind.Tag)) return;
        // Judge by the selection when the button went down: by Tapped this click has already selected the row,
        // so a first click on an unselected name would otherwise count as the second, slow click.
        bool wasOnlySelection = ReferenceEquals(pressedOnlySelected, vm);
        pressedOnlySelected = null;
        slowClick?.Stop();
        if (!wasOnlySelection) return;
        slowClickRow = vm;
        slowClick ??= new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(650) };
        slowClick.Tick -= SlowClickTick;
        slowClick.Tick += SlowClickTick;
        slowClick.Start();
    }

    private void SlowClickTick(object? sender, object e)
    {
        slowClick?.Stop();
        if (slowClickRow is { IsSelected: true } vm && rows.Count(r => r.IsSelected) == 1) BeginRename(vm);
    }

    /// <summary>Double-clicks open the item, so they must not also start a slow-click rename.</summary>
    private void CancelSlowClick() => slowClick?.Stop();
}
