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
        // F5 as an accelerator of the whole window: it works wherever the focus is (the list, the sidebar, a button).
        var f5 = new KeyboardAccelerator { Key = VirtualKey.F5 };
        f5.Invoked += (_, e) =>
        {
            e.Handled = true;
            if (!Binder.Operations.Dialogs.IsOpen(Root.XamlRoot) && !PrefsOpen) Reload();
        };
        Root.KeyboardAccelerators.Add(f5);
        Root.KeyboardAcceleratorPlacementMode = KeyboardAcceleratorPlacementMode.Hidden;
    }

    /// <summary>F5 / Refresh: reads the shown place again from scratch, keeping the selected item selected.</summary>
    internal void Reload()
    {
        if (tree.Folder is not { } folder) return;
        NavigateTo(folder, addToHistory: false, select: SelectedPaths().FirstOrDefault());
    }

    private static bool IsDown(VirtualKey key) =>
        (InputKeyboardSource.GetKeyStateForCurrentThread(key) & CoreVirtualKeyStates.Down) != 0;

    private bool TextBoxFocused => FocusManager.GetFocusedElement(Root.XamlRoot) is TextBox;

    private void RootPreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        // A modal over the window owns the keyboard: no Quick Look, no shortcuts, no type-ahead behind it.
        if (Binder.Operations.Dialogs.IsOpen(Root.XamlRoot)) return;
        bool alt = IsDown(VirtualKey.Menu), ctrl = IsDown(VirtualKey.Control), shift = IsDown(VirtualKey.Shift);
        if (PrefsOpen) { if (PrefsKey(e.Key, ctrl, alt)) e.Handled = true; return; } // Settings is a sheet over everything
        if (PreviewOpen) { if (PreviewKey(e.Key, ctrl)) e.Handled = true; return; } // Quick Look keeps the keys (copying selected text)
        if (e.Key == VirtualKey.Space && !ctrl && !alt && !TextBoxFocused && (DateTime.UtcNow - typeAheadAt).TotalSeconds > 1) { TogglePreview(); e.Handled = true; return; }
        switch (e.Key)
        {
            case VirtualKey.Left when alt: GoBack(); break;
            case VirtualKey.Right when alt: GoForward(); break;
            case VirtualKey.Up when alt: GoUp(); break;
            case VirtualKey.Back when !TextBoxFocused: GoBack(); break;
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
                // On the whole window, not just the file list: typing a name works after clicking the sidebar, the
                // path bar or a toolbar button too. Read from the key press: WinUI doesn't raise CharacterReceived
                // while the list's scroll area has focus, which made typing work only sometimes.
                if (!ctrl && !alt && Binder.Core.Shell.KeyText.Of((uint)e.Key) is { } typed && TypeAhead(typed)) break;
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
        if (tree.Folder is { } f && Binder.Core.Model.Locations.ParentOf(f) is { } parent) NavigateTo(parent);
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

    /// <summary>Type a name's first letters to jump to it (prefix resets after a second's pause). Text boxes, Settings
    /// and Quick Look keep their keys.</summary>
    /// <returns>True when the character was used (the key press is then handled).</returns>
    private bool TypeAhead(char character)
    {
        if (TextBoxFocused || renaming is not null) return false;
        var now = DateTime.UtcNow;
        bool fresh = (now - typeAheadAt).TotalSeconds > 1;
        if (character == ' ' && fresh) return false; // Space on its own is Quick Look
        typeAhead = Binder.Core.Model.TypeAhead.Prefix(typeAhead, fresh, character, settings.TypeAhead);
        typeAheadAt = now;

        var names = rows.Select(r => r.IsNote ? null : r.Entry.Name).ToList();
        int found = Binder.Core.Model.TypeAhead.Find(names, ActiveList.SelectedIndex, typeAhead);
        if (found >= 0) Select(rows[found]);
        return true;
    }
}
