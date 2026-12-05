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
        if (PrefsOpen) { if (PrefsKey(e.Key, ctrl, alt)) e.Handled = true; return; } // Settings is a sheet over everything
        if (PreviewKey(e.Key)) { e.Handled = true; return; }
        if (e.Key == VirtualKey.Space && !ctrl && !alt && !TextBoxFocused && (DateTime.UtcNow - typeAheadAt).TotalSeconds > 1) { TogglePreview(); e.Handled = true; return; }
        switch (e.Key)
        {
            case VirtualKey.Left when alt: GoBack(); break;
            case VirtualKey.Right when alt: GoForward(); break;
            case VirtualKey.Up when alt: GoUp(); break;
            case VirtualKey.Back when !TextBoxFocused: GoBack(); break;
            case VirtualKey.F5: _ = RefreshAsync(); break;
            case VirtualKey.F when ctrl && !shift: OpenSearch(); break;
            case VirtualKey.Number1 when ctrl && !TextBoxFocused: ApplyView(Binder.Core.Settings.ViewMode.List, save: true); break;
            case VirtualKey.Number2 when ctrl && !TextBoxFocused: ApplyView(Binder.Core.Settings.ViewMode.Icons, save: true); break;
            case VirtualKey.Number3 when ctrl && !TextBoxFocused: ApplyView(Binder.Core.Settings.ViewMode.Columns, save: true); break;
            case VirtualKey.Number4 when ctrl && !TextBoxFocused: ApplyView(Binder.Core.Settings.ViewMode.Gallery, save: true); break;
            case VirtualKey.T when ctrl && !shift && !TextBoxFocused: OpenTab(tree.Folder ?? Binder.Core.Shell.KnownFolders.Home); break;
            case VirtualKey.W when ctrl && !shift: if (tabs.Count > 1) CloseTab(activeTab); else Close(); break;
            case VirtualKey.Tab when ctrl: CycleTab(shift ? -1 : 1); break;
            case (VirtualKey)188 when ctrl: _ = ShowSettingsAsync(); break; // Ctrl+,
            case (VirtualKey)190 when ctrl && shift: SetShowHidden(!settings.ShowHidden); break; // Ctrl+Shift+.
            case VirtualKey.P when ctrl && shift: SetPreviewPane(!settings.ShowPreviewPane); break;
            case VirtualKey.I when ctrl && shift && !TextBoxFocused: InvertSelection(); break;
            case VirtualKey.I when ctrl && !shift && !TextBoxFocused: GetInfoSelection(); break;
            default:
                if (!TextBoxFocused && FileCommand(e.Key, ctrl, shift)) break;
                return;
        }
        e.Handled = true;
    }

    /// <summary>File commands (Windows shortcuts). Not while typing in a text box (rename, go-to).</summary>
    private bool FileCommand(VirtualKey key, bool ctrl, bool shift)
    {
        switch (key)
        {
            case VirtualKey.C when ctrl && !shift: CopySelection(cut: false); return true;
            case VirtualKey.X when ctrl && !shift: CopySelection(cut: true); return true;
            case VirtualKey.V when ctrl && !shift: Fire(() => PasteAsync(intoSelectedFolder: false)); return true;
            case VirtualKey.D when ctrl && !shift: Fire(() => DuplicateAsync()); return true;
            case VirtualKey.Z when ctrl && !shift: Fire(() => operations.UndoAsync()); return true;
            case VirtualKey.Y when ctrl && !shift: Fire(() => operations.RedoAsync()); return true;
            case VirtualKey.N when ctrl && shift: Fire(() => NewItemAsync(folderItem: true)); return true;
            case VirtualKey.N when ctrl && IsDown(VirtualKey.Menu): Fire(() => NewFolderWithSelectionAsync()); return true; // Ctrl+Alt+N
            case VirtualKey.F2 when !ctrl: BeginRenameSelection(); return true;
            case VirtualKey.Delete when !ctrl: Fire(() => DeleteSelectionAsync(permanent: shift)); return true;
            default: return false;
        }
    }

    private void RootPointerPressed(object sender, PointerRoutedEventArgs e)
    {
        var props = e.GetCurrentPoint(Root).Properties;
        if (props.IsXButton1Pressed) { GoBack(); e.Handled = true; }
        else if (props.IsXButton2Pressed) { GoForward(); e.Handled = true; }
        else if (props.IsMiddleButtonPressed && MiddleClickOpensTab(e.OriginalSource)) e.Handled = true;
    }

    private void GoUp()
    {
        if (tree.Folder is { } f && Path.GetDirectoryName(f) is { } parent) NavigateTo(parent);
    }

    private void FileListPreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (IsDown(VirtualKey.Menu) || TextBoxFocused) return; // Alt+arrows are history; a rename box keeps its keys
        var vm = ActiveList.SelectedItem as RowVm;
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
        ActiveList.SelectedItem = vm;
        ActiveList.ScrollIntoView(vm);
        (ActiveList.ContainerFromItem(vm) as Microsoft.UI.Xaml.Controls.Primitives.SelectorItem)?.Focus(FocusState.Keyboard);
    }

    /// <summary>Type a name's first letters to jump to it (prefix resets after a second's pause).</summary>
    private void FileListCharacterReceived(UIElement sender, CharacterReceivedRoutedEventArgs e)
    {
        if (char.IsControl(e.Character) || TextBoxFocused || (e.Character == ' ' && typeAhead.Length == 0)) return;
        var now = DateTime.UtcNow;
        typeAhead = (now - typeAheadAt).TotalSeconds > 1 ? e.Character.ToString() : typeAhead + e.Character;
        typeAheadAt = now;

        int start = ActiveList.SelectedIndex;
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
