using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;
using Windows.UI.Core;

namespace Binder;

/// <summary>Windows-convention keyboard and mouse shortcuts.</summary>
public sealed partial class MainWindow
{
    private string typeAhead = "";
    private DateTime typeAheadAt;

    private void ConfigureKeyboard()
    {
        Root.AddHandler(UIElement.PreviewKeyDownEvent, new KeyEventHandler(RootPreviewKeyDown), handledEventsToo: true);
        Root.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler(RootPointerPressed), handledEventsToo: true);
    }

    private static bool IsDown(VirtualKey key) =>
        (InputKeyboardSource.GetKeyStateForCurrentThread(key) & CoreVirtualKeyStates.Down) != 0;

    private bool TextBoxFocused => FocusManager.GetFocusedElement(Root.XamlRoot) is TextBox;

    private void RootPreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        bool alt = IsDown(VirtualKey.Menu), ctrl = IsDown(VirtualKey.Control), shift = IsDown(VirtualKey.Shift);
        switch (e.Key)
        {
            case VirtualKey.Left when alt: GoBack(); break;
            case VirtualKey.Right when alt: GoForward(); break;
            case VirtualKey.Up when alt: GoUp(); break;
            case VirtualKey.Back when !TextBoxFocused: GoBack(); break;
            case VirtualKey.F5: _ = RefreshAsync(); break;
            case (VirtualKey)190 when ctrl && shift: SetShowHidden(!settings.ShowHidden); break; // Ctrl+Shift+.
            default: return;
        }
        e.Handled = true;
    }

    private void RootPointerPressed(object sender, PointerRoutedEventArgs e)
    {
        var props = e.GetCurrentPoint(Root).Properties;
        if (props.IsXButton1Pressed) { GoBack(); e.Handled = true; }
        else if (props.IsXButton2Pressed) { GoForward(); e.Handled = true; }
    }

    private void GoUp()
    {
        if (tree.Folder is { } f && Path.GetDirectoryName(f) is { } parent) NavigateTo(parent);
    }

    private void FileListPreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (IsDown(VirtualKey.Menu)) return; // Alt+arrows are history, handled at the root
        var vm = FileList.SelectedItem as RowVm;
        switch (e.Key)
        {
            case VirtualKey.Enter when vm is not null:
                Open(vm);
                break;
            case VirtualKey.Right when vm is { IsNote: false, Entry.IsFolder: true }:
                if (!tree.IsExpanded(vm.Entry.Path)) _ = ExpandAsync(vm.Entry.Path, 1);
                break;
            case VirtualKey.Left when vm is not null:
                if (vm is { IsNote: false, Entry.IsFolder: true } && tree.IsExpanded(vm.Entry.Path)) Collapse(vm.Entry.Path);
                else SelectParentRow(vm);
                break;
            case VirtualKey.Left or VirtualKey.Right:
                break;
            default:
                return;
        }
        e.Handled = true;
    }

    private void SelectParentRow(RowVm vm)
    {
        int depth = vm.Row.Depth;
        if (depth == 0 && !vm.IsNote) return;
        int target = vm.IsNote ? depth - 1 : depth - 1;
        for (int i = rows.IndexOf(vm) - 1; i >= 0; i--)
        {
            if (rows[i].Row.Depth == target && !rows[i].IsNote)
            {
                Select(rows[i]);
                return;
            }
        }
    }

    private void Select(RowVm vm)
    {
        FileList.SelectedItem = vm;
        FileList.ScrollIntoView(vm);
        (FileList.ContainerFromItem(vm) as ListViewItem)?.Focus(FocusState.Keyboard);
    }

    /// <summary>Type a name's first letters to jump to it (prefix resets after a second's pause).</summary>
    private void FileListCharacterReceived(UIElement sender, CharacterReceivedRoutedEventArgs e)
    {
        if (char.IsControl(e.Character)) return;
        var now = DateTime.UtcNow;
        typeAhead = (now - typeAheadAt).TotalSeconds > 1 ? e.Character.ToString() : typeAhead + e.Character;
        typeAheadAt = now;

        int start = FileList.SelectedIndex;
        // A repeated single letter cycles through matches; a longer prefix searches from the current row.
        int from = typeAhead.Length == 1 ? start + 1 : Math.Max(start, 0);
        for (int n = 0; n < rows.Count; n++)
        {
            var candidate = rows[(from + n) % rows.Count];
            if (!candidate.IsNote && candidate.Entry.Name.StartsWith(typeAhead, StringComparison.CurrentCultureIgnoreCase))
            {
                Select(candidate);
                break;
            }
        }
        e.Handled = true;
    }
}
