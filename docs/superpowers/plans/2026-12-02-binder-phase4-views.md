# Binder Phase 4 (Views & Polish) Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Icons, Columns and Gallery views; Space quick preview; Finder-style colour tags; Share; tabs; a settings dialog; and the opt-in "default file manager" mode (folder opens, Win+E, tray icon, start at login, restore Explorer).

**Architecture:** Core gets the testable pieces — `Tags` (an NTFS alternate data stream `:Binder.Tags`), `Thumbnails` (shell image factory without icon-only), `TextPreview`, `DefaultFileManager` (HKCU registry under an injectable root) and `InstancePipe` (single-instance hand-off). The app adds the three extra views over the same row model (top-level rows when not in List view), an overlay preview, a tag menu, tabs that each own a `NavigationHistory`, a settings dialog, and background mode (tray icon + low-level keyboard hook for Win+E).

**Spec:** `docs/superpowers/specs/2026-12-02-binder-design.md` (phase 4, "Replacing Explorer").

## Global Constraints

- All earlier constraints hold. Tags are metadata only: writing the tag stream never changes a file's content or modified date (the date is restored after writing).
- Default-file-manager mode is opt-in and fully reversible; it only touches `HKCU` (never `HKLM`). Tests use a throwaway root `HKCU\Software\BinderTests`; the executor never turns the real mode on during development.
- Finder tag colours: Red `#FF5F57`, Orange `#FF9F0A`, Yellow `#FFD60A`, Green `#30D158`, Blue `#0A84FF`, Purple `#BF5AF2`, Gray `#98989D`.
- Shortcuts: Space quick preview (Esc/Space closes, arrows move), Ctrl+1/2/3/4 List/Icons/Columns/Gallery, Ctrl+T new tab, Ctrl+W close tab, Ctrl+Tab / Ctrl+Shift+Tab switch tabs, Ctrl+, settings.

## Review Focus

1. **Tagging a read-only file, or one on FAT/exFAT/network (no ADS)** — reported ("Tags can't be saved here"), nothing else changes. Test: Task 1 `Tags_ReadOnlyFile_RestoresAttribute` and `Tags_Unsupported_ReturnsFalse` (path on a non-NTFS location is simulated by a stream-name failure).
2. **Restore Explorer after the default mode was on** — every key Binder wrote is gone and pre-existing defaults are put back. Test: Task 2 `Restore_PutsBackPreviousDefaultVerb`.
3. **Second Binder launch while the background instance runs** — the path opens in the running instance within a second; no duplicate background process. Test: Task 3 `Pipe_SendsPathToServer`.
4. **Preview of a huge or binary file** — preview reads at most 64 KB and shows "No preview" for binary data, never freezing. Test: Task 1 `TextPreview_Binary_IsNull`, `TextPreview_ReadsAtMost64KB`.
5. **Win+E swallowed but the Start menu opening on Win release** — a dummy key is injected before Win is released (manual check in Task 8).

---

### Task 1: Tags, thumbnails, text preview (Core)
**Files:** `src/Binder.Core/Polish/Tags.cs`, `Polish/Thumbnails.cs`, `Polish/TextPreview.cs`; tests `tests/Binder.Core.Tests/Polish/PolishTests.cs`.
**Produces:** `enum TagColor { Red, Orange, Yellow, Green, Blue, Purple, Gray }`; `static class Tags` — `IReadOnlyList<TagColor> Read(string path)`, `bool Write(string path, IReadOnlyList<TagColor> tags)` (empty list deletes the stream; keeps LastWriteTime and read-only attribute), `bool Toggle(string path, TagColor tag)`; `static class Thumbnails` — `Task<IconImage?> GetAsync(string path, int size)` (on `ShellWorkers`, `SIIGBF_THUMBNAILONLY` then icon fallback); `static class TextPreview` — `string? Read(string path)` (≤ 64 KB, BOM/UTF-8 detection, null when NUL bytes in the first 4 KB).
Tests: tags round trip, toggle off removes the stream, content and LastWriteTime unchanged, read-only attribute restored, unsupported path returns false; thumbnail of a generated PNG is non-blank; text preview of UTF-8/UTF-16, binary null, 1 MB file returns ≤ 65,536 chars.

### Task 2: Default file manager registration (Core)
**Files:** `Polish/DefaultFileManager.cs`; tests `Polish/DefaultFileManagerTests.cs`.
**Produces:** `sealed class DefaultFileManager(string classesRoot = @"Software\Classes", string runKey = @"Software\Microsoft\Windows\CurrentVersion\Run")` — `void Enable(string exePath)` (for `Directory`, `Drive`, `Folder`: adds verb `shell\BinderOpen` with `command` = `"exe" "%V"`, saves the previous `shell` default verb under `HKCU\Software\Fezcode\Binder\Saved`, sets default verb `BinderOpen`; adds Run value `Binder` = `"exe" --background`), `void Restore()` (removes those verbs and the Run value, puts saved defaults back), `bool IsEnabled`. All under `HKCU`.
Tests (`HKCU\Software\BinderTests\…`): `Enable_SetsVerbsAndRun`, `Restore_PutsBackPreviousDefaultVerb`, `Restore_WhenNeverEnabled_IsHarmless`.

### Task 3: Single-instance pipe (Core)
**Files:** `Polish/InstancePipe.cs`; tests `Polish/InstancePipeTests.cs`.
**Produces:** `sealed class InstancePipe(string name)` — `IDisposable Serve(Action<string> onPath)` (named pipe server loop), `static bool TrySend(string name, string path, TimeSpan timeout)`.
Tests: `Pipe_SendsPathToServer` (received within 1 s), `Pipe_NoServer_ReturnsFalseQuickly`.

### Task 4: Views (Icons, Columns, Gallery)
**Files:** `MainWindow.Views.cs`; modify `MainWindow.xaml` (IconGrid `GridView`, ColumnsHost, GalleryHost), view pill menu, `BinderSettings.View` (`enum ViewMode { List, Icons, Columns, Gallery }`).
Behaviour: Icons = 96 px tiles, 48 px shell icons/thumbnails, name wrapped two lines, rounded accent selection; Columns = one rounded list per folder level from the current folder, selecting a folder opens the next column, selecting a file shows a preview column; Gallery = large preview of the selected item with a filmstrip of the folder below. In non-List views expanded folders collapse and the view shows top-level rows; selection, commands, context menus and keyboard work through the active view. Ctrl+1..4.
Manual check: switch views in `obj\demo`, open folders, select, Space, delete/undo in Icons view.

### Task 5: Quick preview (Space)
**Files:** `MainWindow.Preview.cs`; overlay in `MainWindow.xaml`.
Behaviour: centered rounded panel (dark, 70% of the window): images → thumbnail 1024 px; text-like files → `TextPreview` in Cascadia Mono; folders/others → 256 px icon + name, kind, size, modified. Space/Esc closes; ↑/↓ moves the selection and updates. Manual check.

### Task 6: Tags and Share
**Files:** `MainWindow.Tags.cs`, `MainWindow.Share.cs`; enable the Tags and Share toolbar buttons; tag dots after names (`RowVm.Tags`, read lazily off the UI thread for realized rows); item menu "Tags ▸".
Share: `IDataTransferManagerInterop.ShowShareUIForWindow(hwnd)`; `DataRequested` provides StorageItems for the selection (files only). Manual check.

### Task 7: Tabs and settings dialog
**Files:** `MainWindow.Tabs.cs`, `Operations/SettingsDialog.cs`; tab strip row under the toolbar (visible with ≥ 2 tabs).
Tabs: each `TabState(NavigationHistory History, string Location)`; Ctrl+T (current location), Ctrl+W, Ctrl+Tab; middle-click a folder or item menu "Open in New Tab". Settings (⋯ → Settings…, Ctrl+,): Window buttons Left/Right, Accent (Magenta `#B8327A`, Blue `#0A84FF`, Purple `#BF5AF2`, Pink `#FF375F`, Orange `#FF9F0A`, Green `#30D158`, Graphite `#8E8E93`), Show hidden files, Default view, "Open folders with Binder (replace File Explorer)" toggle with explanation and a Restore Explorer button. Manual check (toggle not exercised on this machine).

### Task 8: Background mode
**Files:** `App.xaml.cs` (multi-window, `--background`, pipe hand-off), `Background/TrayIcon.cs`, `Background/WinEHook.cs`.
Behaviour: `Binder.exe --background` starts with no window, tray icon (menu: New Window, Settings…, Quit Binder), Win+E opens a new window (hook swallows E, injects VK 0xE8 so Start doesn't open), closing the last window keeps the process. Any launch with a path first tries `InstancePipe.TrySend("Binder.Instance", path)`; if a background instance answers, the new process exits. Manual check with `--background` (not registered at login on this machine).

### Task 9: Docs and gate
README (views, preview, tags, tabs, settings, default mode), AGENTS; suite green; build; commit.
