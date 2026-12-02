# Binder Phase 2 (Operate) Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Copy, cut, paste, duplicate, rename, new folder/file, recycle and permanent delete with undo/redo, Binder's own conflict prompt and progress panel, clipboard and drag-and-drop interop with Explorer, Binder's context menu plus the full Windows menu under "More options", and Compress to ZIP.

**Architecture:** Core gets an `Operations` area: pure naming and conflict planning (tested against temp folders), an `IFileOperation` executor with a progress sink, Recycle Bin restore, undo history, a CF_HDROP clipboard and a native context-menu host. The app adds an `OperationsController` (runs plans on a worker, shows the conflict prompt and progress panel, records undo) and wires commands to keyboard, context menu and drag-and-drop.

**Tech Stack:** C# / .NET 10, WinUI 3 (Windows App SDK 1.8), shell COM (`IFileOperation`, `IFileOperationProgressSink`, `IContextMenu`/`IContextMenu3`), Win32 clipboard, `System.IO.Compression`, xUnit.

**Spec:** `docs/superpowers/specs/2026-12-02-binder-design.md` (sections "File operations", "Conflicts", "Context menu", "Drag and drop", "Keyboard", phase 2).

## Global Constraints

- Binder never implements its own copy/move/delete byte-shuffling: every copy, move, rename, delete, recycle and new item goes through `IFileOperation`. (Creating a new ZIP archive with `System.IO.Compression` writes only the new archive.)
- Nothing is ever overwritten silently: only items the user resolved as **Replace** may overwrite; a clash that appears mid-operation gets the stock Windows prompt (no `FOF_NOCONFIRMATION` on copy/move).
- Delete = Recycle Bin (`FOFX_RECYCLEONDELETE`); Shift+Delete = permanent, after Binder's own confirmation.
- Windows naming conventions: `name - Copy.ext`, `name - Copy (2).ext`, keep-both `name (2).ext`, `New folder`, `New folder (2)`, `New Text Document.txt`.
- Keyboard (Windows): Ctrl+C / Ctrl+X / Ctrl+V, Ctrl+D duplicate, F2 rename, Delete, Shift+Delete, Ctrl+Z / Ctrl+Y, Ctrl+Shift+N new folder, Enter commits rename, Esc cancels.
- Work on `main` (user's instruction). Look and feel follow the Finder screenshot (rounded, Inter, dark).
- Settings/logs stay in `%LOCALAPPDATA%\Binder`; tests must not leave items in the user's Recycle Bin.

## Review Focus

1. **Pasting a folder into itself or one of its own sub-folders** — refused with a message, nothing copied. Test: Task 2 `Plan_FolderIntoItself_IsRefused`.
2. **Pasting into the folder the items came from** — makes `name - Copy` items without asking (Explorer behaviour), never a clash prompt. Test: Task 2 `Plan_CopyIntoSameFolder_MakesCopies`.
3. **A file in use or access denied mid-operation** — that item fails and is reported; the rest continue; the source is never lost. Test: Task 3 `Move_LockedFile_ReportsFailureAndKeepsSource`.
4. **Rename to an invalid name** (`CON`, trailing dot/space, `a/b`, empty, an existing name) — rejected with a reason, nothing renamed. Test: Task 1 `Validate_RejectsInvalidNames`.
5. **Undo after the world changed** (the original location now holds another file) — undo never overwrites; it reports what it could not undo. Test: Task 4 `Undo_MoveBack_DoesNotOverwrite`.

---

## File Structure

```
src/Binder.Core/Operations/
  Names.cs              naming rules (copy / keep-both / new item) + validation
  ConflictPlanner.cs    clash scan, resolutions, merge expansion -> flat PlannedOp list
  ShellFileOperation.cs IFileOperation executor + progress sink + cancel
  RecycleBin.cs         find and restore recycled items
  UndoHistory.cs        undo/redo records and their inverse plans
  FileClipboard.cs      CF_HDROP + Preferred DropEffect read/write
  ZipMaker.cs           Compress to ZIP
  NativeContextMenu.cs  IContextMenu host ("More options")
  OperationsInterop.cs  COM declarations for the above
src/Binder/
  Operations/OperationsController.cs   runs plans, prompts, progress, undo, refresh
  Operations/ConflictDialog.xaml(.cs)  Finder-style Replace / Skip / Keep both prompt
  Operations/ProgressPanel.xaml(.cs)   bottom progress panel with Cancel
  MainWindow.Commands.cs               command handlers (copy, paste, delete, …)
  MainWindow.ContextMenu.cs            Binder menu + "More options"
  MainWindow.DragDrop.cs               drag out / drop in
  MainWindow.Rename.cs                 inline rename
tests/Binder.Core.Tests/Operations/*Tests.cs
```

---

### Task 1: Naming rules and validation

**Files:** Create `src/Binder.Core/Operations/Names.cs`; test `tests/Binder.Core.Tests/Operations/NamesTests.cs`.

**Interfaces — Produces:**
- `static string Names.CopyName(string name, Func<string, bool> exists)` → `"a - Copy.txt"`, then `"a - Copy (2).txt"`…; folders (no extension) `"Docs - Copy"`.
- `static string Names.KeepBothName(string name, Func<string, bool> exists)` → `"a (2).txt"`, `"a (3).txt"`…
- `static string Names.NewItemName(string baseName, string extension, Func<string, bool> exists)` → `"New folder"`, `"New folder (2)"`; `"New Text Document.txt"`.
- `static string? Names.Validate(string newName, string folder, string? currentName)` → `null` if fine, otherwise a user-facing reason.

- [ ] **Step 1: Failing tests**

```csharp
Func<string,bool> none = _ => false;
Assert.Equal("a - Copy.txt", Names.CopyName("a.txt", none));
Assert.Equal("a - Copy (2).txt", Names.CopyName("a.txt", n => n == "a - Copy.txt"));
Assert.Equal("Docs - Copy", Names.CopyName("Docs", none));
Assert.Equal("a (2).txt", Names.KeepBothName("a.txt", none));
Assert.Equal("a (3).txt", Names.KeepBothName("a.txt", n => n == "a (2).txt"));
Assert.Equal("New folder (2)", Names.NewItemName("New folder", "", n => n == "New folder"));
Assert.Equal("New Text Document.txt", Names.NewItemName("New Text Document", ".txt", none));
// Validate_RejectsInvalidNames (temp folder containing "taken.txt")
Assert.NotNull(Names.Validate("", dir, "a.txt"));
Assert.NotNull(Names.Validate("CON", dir, "a.txt"));
Assert.NotNull(Names.Validate("con.txt", dir, "a.txt"));
Assert.NotNull(Names.Validate("trailing.", dir, "a.txt"));
Assert.NotNull(Names.Validate("trailing ", dir, "a.txt"));
Assert.NotNull(Names.Validate("a/b", dir, "a.txt"));
Assert.NotNull(Names.Validate("taken.txt", dir, "a.txt"));
Assert.Null(Names.Validate("A.TXT", dir, "a.txt"));   // case-only rename is allowed
Assert.Null(Names.Validate("fine name.md", dir, "a.txt"));
```

- [ ] **Step 2:** `dotnet test tests/Binder.Core.Tests --filter Names` → FAIL (missing types).
- [ ] **Step 3:** Implement. Reserved device names: CON, PRN, AUX, NUL, COM1–9, LPT1–9 (with any extension). Invalid chars: `Path.GetInvalidFileNameChars()`. Max name length 255.
- [ ] **Step 4:** Re-run → PASS.
- [ ] **Step 5:** Commit `feat(core): Windows naming rules for copies, new items and rename validation`.

---

### Task 2: Conflict planner

**Files:** Create `src/Binder.Core/Operations/ConflictPlanner.cs`; test `Operations/ConflictPlannerTests.cs`.

**Interfaces:**
- Consumes: `Names` (Task 1).
- Produces:
  - `enum TransferKind { Copy, Move }`
  - `enum Resolution { Replace, Skip, KeepBoth, Merge }` (Merge only for folder-onto-folder)
  - `sealed record Clash(string Source, string Existing, bool BothFolders)`
  - `interface IClashResolver { Task<(Resolution Choice, bool ApplyToAll)> ResolveAsync(Clash clash, CancellationToken ct); }`
  - `sealed record PlannedOp(TransferKind Kind, string Source, string DestinationFolder, string? NewName, bool Overwrite)`
  - `sealed record TransferPlan(IReadOnlyList<PlannedOp> Ops, string? Refusal, IReadOnlyList<string> FoldersToRemoveAfterMove)` (Refusal non-null → nothing to do, show it)
  - `static Task<TransferPlan> ConflictPlanner.PlanAsync(TransferKind kind, IReadOnlyList<string> sources, string destinationFolder, IClashResolver resolver, CancellationToken ct)`

Rules: copying into the source's own folder → `PlannedOp` with `NewName = Names.CopyName(...)`, no prompt; moving into the own folder → no-op (dropped). A folder into itself or its sub-folder → `Refusal = "You can't copy a folder into itself."` (or "move"). Clash → ask the resolver unless an "apply to all" answer for the same clash type (file vs folder) is stored. Replace → `Overwrite = true`; KeepBoth → `NewName = Names.KeepBothName(...)`; Skip → dropped; Merge → recurse into the folder's children with destination = existing folder (inner clashes are asked too). Moving a folder with Merge emits only its children and adds the source folder to `FoldersToRemoveAfterMove`; the executor recycles each of those only if it is empty afterwards.

- [ ] **Step 1: Failing tests** (real temp trees; a scripted `IClashResolver` returning queued answers and recording questions)

```csharp
// Plan_NoClash_CopiesAsIs: 1 op, Overwrite false, NewName null
// Plan_CopyIntoSameFolder_MakesCopies: source dir == dest → NewName "a - Copy.txt", resolver never asked
// Plan_FolderIntoItself_IsRefused: copy D into D\sub → Refusal contains "into itself", Ops empty
// Plan_Replace_SetsOverwrite / Plan_Skip_DropsItem / Plan_KeepBoth_RenamesToNumbered ("a (2).txt")
// Plan_ApplyToAll_AsksOnce: 3 clashing files, first answer (Skip, applyToAll: true) → resolver asked once, Ops empty
// Plan_Merge_RecursesAndAsksInnerClashes: dest has X\a.txt, source X\{a.txt,b.txt}; answers Merge then Replace →
//   Ops == [{Source X\a.txt, Dest dest\X, Overwrite true}, {Source X\b.txt, Dest dest\X, Overwrite false}]
// Plan_MoveIntoSameFolder_IsNoOp
// Plan_Cancelled_Throws (resolver throws OperationCanceledException → propagates)
```

- [ ] **Step 2:** Run → FAIL. **Step 3:** Implement. **Step 4:** Run → PASS.
- [ ] **Step 5:** Commit `feat(core): conflict planner with replace/skip/keep-both/merge`.

---

### Task 3: IFileOperation executor

**Files:** Create `Operations/OperationsInterop.cs`, `Operations/ShellFileOperation.cs`; test `Operations/ShellFileOperationTests.cs`.

**Interfaces:**
- Consumes: `PlannedOp`, `TransferPlan` (Task 2); runs on `ShellWorkers` (existing, `Binder.Core.Shell`) — use a dedicated `new ShellWorkers(1)` per operation so a long copy never blocks icons.
- Produces:
  - `sealed record OpProgress(long DoneBytes, long TotalBytes, int DoneItems, int TotalItems, string? CurrentName)`
  - `sealed record OpFailure(string Path, string Message)`
  - `sealed record OpResult(bool Cancelled, IReadOnlyList<OpFailure> Failures, IReadOnlyList<(string From, string To)> Done)` (`Done` maps each source to its final path; used for undo and selection)
  - `static class ShellFileOperation` with
    `Task<OpResult> TransferAsync(TransferPlan plan, IProgress<OpProgress>? progress, CancellationToken ct)`,
    `Task<OpResult> RenameAsync(string path, string newName)`,
    `Task<OpResult> DeleteAsync(IReadOnlyList<string> paths, bool permanent, IProgress<OpProgress>? progress, CancellationToken ct)`,
    `Task<OpResult> NewItemAsync(string folder, string name, bool folderItem)`.

Flags: copy/move use `FOF_NOCONFIRMMKDIR | FOF_SILENT | FOF_NOERRORUI | FOFX_NOMINIMIZEBOX` — no Windows progress or error dialogs; per-item failures are collected from the sink's `PostXxxItem` HRESULTs. They do **not** set `FOF_NOCONFIRMATION`, so a clash that appears mid-operation still gets the stock Windows prompt. Ops the user resolved as Replace run in a second `IFileOperation` that adds `FOF_NOCONFIRMATION`. Delete: `FOF_NOCONFIRMATION | FOF_SILENT | FOF_NOERRORUI`, plus `FOFX_RECYCLEONDELETE | FOF_ALLOWUNDO` unless `permanent`. Cancel: the sink's `PreXxxItem` returns `COPYENGINE_E_USER_CANCELLED` once `ct` is cancelled. `Done` comes from `PostCopyItem/PostMoveItem/PostRenameItem/PostNewItem` (`psiNewlyCreated` display path). Test hook: `internal static bool RenameOnCollisionForTests` adds `FOF_RENAMEONCOLLISION` so an unplanned clash in tests produces a renamed copy instead of a modal prompt.

- [ ] **Step 1: Failing tests** (temp folders; recycled test items are purged in `finally` via `RecycleBin.PurgeAsync` from Task 4 — until Task 4 exists, delete tests use `permanent: true` and the recycle test lands in Task 4)

```csharp
// Copy_File_CreatesCopyAndReportsDone: Done[0].To == dest\a.txt, source still exists
// Move_Folder_MovesTree
// Copy_WithNewName_UsesIt ("a - Copy.txt")
// Copy_OverwriteOp_ReplacesContent: dest a.txt "old", source "new" → dest content "new"
// Copy_RuntimeClash_IsNeverSilentlyOverwritten: plan made with no clash, then dest\a.txt ("theirs") is created;
//   with RenameOnCollisionForTests = true → dest\a.txt still "theirs" and a renamed copy holds the source content
// Move_LockedFile_ReportsFailureAndKeepsSource: open source with FileShare.None → Failures.Count == 1, source exists
// Rename_ChangesName / NewItem_Folder_Creates "New folder"
// Delete_Permanent_RemovesItem
// Transfer_Cancelled_StopsEarly: 200 files, cancel after first progress report → Cancelled == true, < 200 copied
// Progress_Reports_Increasing: DoneItems ends == TotalItems
```

- [ ] **Step 2:** Run → FAIL. **Step 3:** Implement (COM interfaces `IFileOperation` {3ad05575-8857-4850-9277-11b85bdb8e09}, `IFileOperationProgressSink` {04b0f1a7-9490-44bc-96e1-4296a31252e2}, CLSID FileOperation {3ad05575-8857-4850-9277-11b85bdb8e09}… verify GUIDs against the Windows SDK `shobjidl_core.h` before use). **Step 4:** Run → PASS.
- [ ] **Step 5:** Commit `feat(core): IFileOperation executor with progress, cancel and per-item failures`.

---

### Task 4: Recycle Bin restore and undo history

**Files:** Create `Operations/RecycleBin.cs`, `Operations/UndoHistory.cs`; tests `Operations/RecycleBinTests.cs`, `Operations/UndoHistoryTests.cs`.

**Interfaces:**
- Consumes: `ShellFileOperation`, `ConflictPlanner` (Tasks 2–3).
- Produces:
  - `static class RecycleBin` — `Task<string?> RestoreAsync(string originalPath, DateTime deletedAfterUtc)` (finds the newest recycled item whose `System.Recycle.DeletedFrom` + name match and moves it back; returns the restored path or null), `Task PurgeAsync(string originalPath)` (permanently deletes matching recycled items — tests only).
  - `abstract record UndoEntry(string Description)` with `sealed record` cases `Copied(IReadOnlyList<string> Created)`, `Moved(IReadOnlyList<(string From, string To)> Pairs)`, `Renamed(string OldPath, string NewPath)`, `Created(string Path)`, `Recycled(IReadOnlyList<string> OriginalPaths, DateTime AtUtc)`.
  - `sealed class UndoHistory` — `void Record(UndoEntry e)` (clears redo), `bool CanUndo / CanRedo`, `Task<UndoOutcome> UndoAsync()`, `Task<UndoOutcome> RedoAsync()`; `sealed record UndoOutcome(string Description, IReadOnlyList<string> NotUndone)`.
  Inverses: Copied → recycle the copies; Moved → move each `To` back to its `From` folder **only if the original name is free** (else listed in `NotUndone`); Renamed → rename back if free; Created → recycle; Recycled → `RecycleBin.RestoreAsync` each. Redo re-applies the original action.

- [ ] **Step 1: Failing tests**

```csharp
// Recycle_ThenRestore_PutsFileBack (DeleteAsync permanent:false, then RestoreAsync(original, startUtc) → file exists; finally PurgeAsync)
// Undo_Copy_RecyclesCopies; Undo_Move_MovesBack; Undo_Rename_RenamesBack; Undo_NewFolder_Recycles
// Undo_Recycle_Restores
// Undo_MoveBack_DoesNotOverwrite: after the move, create a new file at the original path → NotUndone contains it, both files intact
// Redo_AfterUndo_ReappliesRename; Record_ClearsRedo
```

- [ ] **Step 2:** Run → FAIL. **Step 3:** Implement. **Step 4:** Run → PASS.
- [ ] **Step 5:** Commit `feat(core): recycle bin restore and undo/redo history`.

---

### Task 5: Clipboard and ZIP

**Files:** Create `Operations/FileClipboard.cs`, `Operations/ZipMaker.cs`; tests `Operations/FileClipboardTests.cs`, `Operations/ZipMakerTests.cs`.

**Interfaces — Produces:**
- `static class FileClipboard` — `bool SetFiles(IReadOnlyList<string> paths, bool cut)` (CF_HDROP `DROPFILES` with `fWide = 1` + registered `"Preferred DropEffect"` = 2 for cut, 5 for copy), `(IReadOnlyList<string> Paths, bool Cut)? GetFiles()`, `bool HasFiles()`. Raw Win32 clipboard (`OpenClipboard(0)`, retry up to 10× 20 ms when another app holds it).
- `static class ZipMaker` — `Task<string> CreateAsync(IReadOnlyList<string> sources, string destinationFolder, IProgress<OpProgress>? progress, CancellationToken ct)`; archive name: single source → `"<name>.zip"`, several → `"Archive.zip"`, uniquified with `Names.KeepBothName`; folders added recursively with relative paths; on cancel the partial archive is deleted.

- [ ] **Step 1: Failing tests** — clipboard tests save and restore the previous clipboard text.

```csharp
// Clipboard_RoundTrip_Copy: SetFiles([a, b], cut:false) → GetFiles() == ([a, b], false)
// Clipboard_RoundTrip_Cut → Cut == true
// Clipboard_UnicodePaths: "Café ☕.txt" survives
// Zip_SingleFolder_NamedAfterIt: "Docs.zip" containing "Docs/a.txt"
// Zip_Multiple_IsArchiveZip_AndUniquified: existing "Archive.zip" → "Archive (2).zip"
// Zip_Cancelled_LeavesNoFile
```

- [ ] **Step 2:** Run → FAIL. **Step 3:** Implement. **Step 4:** Run → PASS.
- [ ] **Step 5:** Commit `feat(core): file clipboard (Explorer-compatible) and Compress to ZIP`.

---

### Task 6: Native context menu host ("More options")

**Files:** Create `Operations/NativeContextMenu.cs`; test `Operations/NativeContextMenuTests.cs`.

**Interfaces — Produces:**
- `sealed class NativeContextMenu : IDisposable` — `static NativeContextMenu? Create(IReadOnlyList<string> paths)` (all in one folder: `SHParseDisplayName` → parent `IShellFolder` via `SHBindToParent` → `GetUIObjectOf(IID_IContextMenu)`; a folder background: `CreateViewObject`), `int ItemCount` (after `QueryContextMenu` into a popup `HMENU` with `CMF_NORMAL | CMF_EXPLORE | CMF_CANRENAME`), `bool Show(nint hwnd, int screenX, int screenY)` (`TrackPopupMenuEx(TPM_RETURNCMD)` then `InvokeCommand`), `bool HandleMenuMessage(uint msg, nuint wParam, nint lParam, out nint result)` (forwards `WM_INITMENUPOPUP`, `WM_DRAWITEM`, `WM_MEASUREITEM`, `WM_MENUCHAR` to `IContextMenu3/2` so "Send to" and shell-extension submenus fill in). The "Rename" verb is intercepted (returns false so the app starts inline rename) via `GetCommandString(GCS_VERBW) == "rename"`.

- [ ] **Step 1: Failing tests** (STA via `ShellWorkers`)

```csharp
// Menu_ForFile_HasItems: Create([temp\a.txt]).ItemCount > 3
// Menu_ForFolderBackground_HasItems
// Menu_MixedFolders_ReturnsNull (paths from two different folders)
```

- [ ] **Step 2:** Run → FAIL. **Step 3:** Implement. **Step 4:** Run → PASS.
- [ ] **Step 5:** Commit `feat(core): native shell context menu host`.

---

### Task 7: Operations controller, conflict prompt, progress panel

**Files:** Create `src/Binder/Operations/OperationsController.cs`, `ConflictDialog.xaml(.cs)`, `ProgressPanel.xaml(.cs)`; modify `MainWindow.xaml` (host the panel at the bottom of `ListHost`), `MainWindow.FileList.cs` (expose `SelectPaths(IEnumerable<string>)`).

**Interfaces:**
- Consumes: Tasks 1–5.
- Produces (`OperationsController`, one per window): `Task CopyOrMoveAsync(TransferKind kind, IReadOnlyList<string> sources, string destination)`, `Task DeleteAsync(IReadOnlyList<string> paths, bool permanent)`, `Task<string?> RenameAsync(string path, string newName)` (validates with `Names.Validate`, shows reason in the banner), `Task<string?> NewItemAsync(string folder, bool folderItem)`, `Task DuplicateAsync(IReadOnlyList<string> paths)`, `Task CompressAsync(IReadOnlyList<string> paths)`, `Task UndoAsync()`, `Task RedoAsync()`, `bool CanUndo`, `bool CanRedo`, `event Action<IReadOnlyList<string>>? Completed` (final paths → window refreshes and selects them).

Behaviour: one operation at a time per window (later ones queue). The controller implements `IClashResolver` with `ConflictDialog`: title "An item named “a.txt” already exists in “Docs”", buttons **Replace** (or **Merge** for folders), **Keep Both**, **Skip**, a "Apply to all" checkbox, Esc = cancel the whole operation; Finder look (rounded 14, dark, Inter, accent primary button). `ProgressPanel`: rounded bar pinned above the path bar — "Copying 3 of 12 — report.txt", progress bar (accent), Cancel button; appears only when an operation runs longer than 400 ms; failures afterwards show in the banner ("2 items couldn't be moved: …"). Shift+Delete confirmation: "Permanently delete 3 items? You can't undo this." with **Delete** (red) / **Cancel**. Every successful operation records its `UndoEntry`.

- [ ] **Step 1:** Implement controller + dialogs.
- [ ] **Step 2: Manual check** (temporary debug menu not needed — Task 8 wires commands): build succeeds; `dotnet test` all green.
- [ ] **Step 3:** Commit `feat(app): operations controller with conflict prompt and progress panel`.

---

### Task 8: Commands, keyboard, inline rename, context menus

**Files:** Create `MainWindow.Commands.cs`, `MainWindow.Rename.cs`, `MainWindow.ContextMenu.cs`; modify `MainWindow.xaml` (rename `TextBox` in the row template, bound to `RowVm.IsRenaming`), `Rows.cs` (`IsRenaming`, `RenameText`), `MainWindow.Keyboard.cs`, `MainWindow.Chrome.cs` (forward menu messages to `NativeContextMenu.HandleMenuMessage` through the existing window subclass point — add one).

**Interfaces:** Consumes `OperationsController`, `FileClipboard`, `NativeContextMenu`.

Commands (selection = selected non-note rows; "here" = the selected folder row if exactly one folder is selected and the command is Paste from its context menu, otherwise the current folder):
- Copy/Cut → `FileClipboard.SetFiles`; cut rows dim to 50% until pasted or the clipboard changes.
- Paste → `FileClipboard.GetFiles` → `CopyOrMoveAsync(cut ? Move : Copy, …, here)`; after a cut-paste the clipboard is cleared (Explorer behaviour).
- Duplicate (Ctrl+D), Rename (F2 or a slow second click on a selected name), Delete / Shift+Delete, New Folder (Ctrl+Shift+N → created, selected, inline rename starts), New Text Document (background menu), Undo/Redo (Ctrl+Z / Ctrl+Y; also ⋯ menu items with the entry description "Undo Rename"), Compress to ZIP, Copy Path, Properties (`SHObjectProperties`), Open, Open With.
- Inline rename: the name cell becomes a TextBox (rounded, Inter) with the name selected **without the extension**; Enter commits via `RenameAsync`, Esc cancels, focus loss commits.
- Context menu on a row (selects it first if not selected): Open, Open With ▸ (Choose another app…), — , Copy, Cut, Paste, Duplicate, Rename, Move to Recycle Bin, — , Compress to ZIP, Copy Path, Properties, — , **More options** (native menu at the pointer). On empty space: New Folder, New Text Document, Paste, — , Copy Path, Open in Terminal, Properties (of the folder), — , More options (folder background menu). Menus are Finder-styled `MenuFlyout`s (rounded 10, Inter).

- [ ] **Step 1:** Implement.
- [ ] **Step 2: Manual check** in `obj\demo` copies: copy/paste within and across folders; paste into the same folder makes "- Copy"; cut/paste moves; clash prompt for each choice incl. Apply to all and Merge; Delete then Ctrl+Z restores; Shift+Delete asks; F2 rename incl. invalid name message; Ctrl+Shift+N; Duplicate; Compress; More options shows the Windows menu with Send to submenu populated; copy in Binder → paste in Explorer and vice versa.
- [ ] **Step 3:** Commit `feat(app): file commands, inline rename and context menus`.

---

### Task 9: Drag and drop

**Files:** Create `MainWindow.DragDrop.cs`; modify `MainWindow.xaml` (`CanDragItems`, `AllowDrop` on the list, sidebar items, path-bar crumbs).

Rules (Explorer): same volume → move, different volume → copy; Ctrl forces copy, Shift forces move; drop on a folder row / sidebar item / crumb targets that folder, elsewhere the current folder; dropping onto the source folder is a no-op; the drop target row highlights (accent outline, rounded). Drag out: `DataPackage.SetStorageItems` with `StorageFile/StorageFolder.GetXxxFromPathAsync` (deferral) plus `RequestedOperation = Copy | Move`; Binder refreshes when the target app moved items away (watcher).

- [ ] **Step 1:** Implement.
- [ ] **Step 2: Manual check:** drag within Binder (move, Ctrl-copy), to a folder row, to a sidebar item; drag from Explorer into Binder; drag from Binder to the desktop and into a browser upload box.
- [ ] **Step 3:** Commit `feat(app): drag and drop in and out`.

---

### Task 10: Docs and user test gate

- [ ] Update `README.md` (phase 2 features + shortcuts table), `AGENTS.md` (Operations safety notes: IFileOperation only, Replace-only overwrite, tests purge the Recycle Bin).
- [ ] `dotnet test` green; `.\build.ps1` → Done.
- [ ] Commit `docs: phase 2`. Hand `dist\win-x64\Binder.exe` to the user; phase 3 starts after they confirm.
