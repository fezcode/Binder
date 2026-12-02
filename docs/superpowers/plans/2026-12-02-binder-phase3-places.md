# Binder Phase 3 (Find & Places) Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Virtual places (This PC, Recycle Bin with restore/empty, Network, Recents, Shared), ZIP files browsable as folders, editable Favorites, and search (Windows Search index with a filename-scan fallback).

**Architecture:** Locations stay strings so history, settings and the path bar keep working. Real folders are paths; virtual places use a `binder:` scheme (`binder:thispc`, `binder:recycle`, `binder:network`, `binder:recents`, `binder:shared`, `binder:search?in=<folder>&q=<text>`); a path that runs *through* a `.zip` file is a ZIP location. Core gets a `LocationReader` that dispatches by kind and returns the existing `ReadResult`, so the list, sorting, icons and status line need no change. Virtual views are read-only for file operations except their own commands (Restore, Empty Recycle Bin, Extract All).

**Tech Stack:** C# / .NET 10, WinUI 3, `System.IO.Compression`, `System.Data.OleDb` (Windows Search `Search.CollatorDSO`), `NetShareEnum`, `IShellLinkW`, `SHEmptyRecycleBinW`, xUnit.

**Spec:** `docs/superpowers/specs/2026-12-02-binder-design.md` (phase 3: search, Recents, favorites editing, Network, Recycle Bin view, ZIP folders, properties).

## Global Constraints

- All earlier constraints hold (IFileOperation for every copy/move/delete/restore; nothing overwritten silently; Windows 11; look per the screenshot).
- `FileEntry` gains an optional `string? Detail` (shown in the Kind column when set: "Deleted from C:\Docs", "\\server\share", "In C:\Docs" for search hits) — existing callers unchanged.
- Phones (MTP) are out of scope for this phase (ruling: they need the WPD API and real devices to test).
- Search never blocks the UI: results stream in batches of ≤ 200 and the search is cancelled when the user navigates or types again.

## Review Focus

1. **A ZIP with nested folders, odd names or a corrupt file** — browsing shows its tree; a corrupt archive shows "Couldn't read this archive" instead of crashing. Test: Task 2 `Zip_Corrupt_ReturnsError`.
2. **Recycle Bin items from several drives with the same name** — each appears once with its own original location; restoring one never touches the other. Test: Task 3 `Recycle_SameNameTwice_ListsBoth`.
3. **Searching a huge tree (C:\Windows)** — results start appearing quickly and stop when cancelled. Test: Task 5 `Scan_Cancelled_StopsPromptly`.
4. **A Recents shortcut whose target was deleted** — skipped, not shown as a broken row. Test: Task 4 `Recents_MissingTarget_Skipped`.
5. **Unreachable network server** — "Couldn't reach \\server" message, no hang of the UI. Test: Task 4 `Shares_UnknownServer_ReturnsError` (bounded time).

---

### Task 1: Location model and dispatcher
**Files:** Create `src/Binder.Core/Places/Location.cs`, `Places/LocationReader.cs`; modify `Model/FileEntry.cs` (add `Detail`); test `tests/Binder.Core.Tests/Places/LocationTests.cs`.
**Produces:** `enum LocationKind { Folder, Zip, ThisPc, Recycle, Network, Server, Recents, Shared, Search }`; `static class Location` — `LocationKind KindOf(string)`, `string Title(string)` ("This PC", "Recycle Bin", "Network", "Recents", "Shared", "Search “q”", zip → file or inner folder name), `bool IsVirtual(string)`, `bool IsWritable(string)` (true only for real folders), `string Search(string folder, string query)`, `(string Folder, string Query)? ParseSearch(string)`, `(string ZipFile, string Inner)? SplitZip(string)`, constants `ThisPc`, `RecycleBin`, `Network`, `Recents`, `Shared`; `sealed class LocationReader(FolderReader folders)` — `Task<ReadResult> ReadAsync(string location, bool showHidden, CancellationToken ct)` dispatching to the readers of Tasks 2–4 (search is streamed separately, Task 5).
Tests: `KindOf` for each form (`C:\a`, `C:\a\b.zip`, `C:\a\b.zip\in\x`, `binder:recycle`, `\\server`, `\\server\share` → Folder, `binder:search?in=C%3A%5Ca&q=x`); `SplitZip("C:\a\b.zip\in\x")` == ("C:\a\b.zip", "in/x"); search round-trip with spaces and `&`; `ThisPc` read lists the system drive as a folder entry.

### Task 2: ZIP as a folder
**Files:** Create `Places/ZipReader.cs`; test `Places/ZipReaderTests.cs`.
**Produces:** `static class ZipReader` — `ReadResult Read(string zipFile, string inner)` (direct children of `inner`; folders synthesised from entry paths; sizes = uncompressed; dates = entry LastWriteTime; paths `<zip>\inner\name`), `Task<string> ExtractForOpenAsync(string zipLocation, CancellationToken ct)` (extracts one entry to `%TEMP%\Binder\zip\<hash>\name` and returns that path), `Task<string> ExtractAllAsync(string zipFile, CancellationToken ct)` (into a new sibling folder named after the archive, uniquified with `Names.KeepBothName`; never overwrites).
Tests: `Zip_Root_ListsTopLevelFilesAndFolders`, `Zip_Inner_ListsChildren`, `Zip_Corrupt_ReturnsError` (Status Error, message), `Zip_ExtractForOpen_WritesTempFile`, `Zip_ExtractAll_NewUniqueFolder`.

### Task 3: Recycle Bin view
**Files:** modify `Operations/RecycleBin.cs`; create `Places/RecycleView.cs`; test `Places/RecycleViewTests.cs`.
**Produces:** `RecycleBin.All()` → `IReadOnlyList<RecycledItem>` over every fixed drive; `RecycleView.Read()` → entries (Name = original name, Path = `$R` data path, Modified = deletion time (local), Size, Kind from shell, Detail "Deleted from <folder>"); `RecycleBin.RestoreItemAsync(RecycledItem)` (restore that exact record; same no-overwrite rule); `RecycleBin.Find(dataPath)` → record; `RecycleBin.EmptyAsync(nint owner)` via `SHEmptyRecycleBinW(owner, null, 0)` (Windows shows its own confirmation — Binder never empties without it).
Tests: `Recycle_ListsRecycledItemWithOriginalFolder`, `Recycle_SameNameTwice_ListsBoth` (two files named `twin.txt` from two folders), `RestoreItem_RestoresThatRecordOnly`; all purge in `finally`.

### Task 4: Network, Shared and Recents
**Files:** create `Places/NetworkPlaces.cs`, `Places/RecentsReader.cs`; test `Places/PlacesTests.cs`.
**Produces:** `NetworkPlaces.Read()` → mapped network drives (`DriveType.Network`) + Network Shortcuts folder entries (`%APPDATA%\Microsoft\Windows\Network Shortcuts`); `NetworkPlaces.ReadServer(string server, CancellationToken ct)` → shares via `NetShareEnum` (level 1, disk shares only, `$` admin shares hidden) as folder entries `\\server\share`, bounded to 8 s → Error "Couldn't reach \\server"; `NetworkPlaces.ReadShared()` → this PC's shares (`NetShareEnum(null)`), Detail = local path; `RecentsReader.Read(int max = 200)` → targets of `%APPDATA%\Microsoft\Windows\Recent\*.lnk` resolved with `IShellLinkW`, newest first, missing targets skipped, duplicates collapsed.
Tests: `Shared_ReturnsWithoutError`, `Shares_UnknownServer_ReturnsError` (`\\binder-no-such-host`, completes < 10 s), `Recents_ResolvesShortcut` (create a .lnk in a temp "recent" folder via an overload `Read(string recentFolder, int max)`), `Recents_MissingTarget_Skipped`.

### Task 5: Search
**Files:** create `Places/Search.cs`; test `Places/SearchTests.cs`.
**Produces:** `sealed record SearchBatch(IReadOnlyList<FileEntry> Hits, bool Done, string Source)`; `static class FileSearch` — `IAsyncEnumerable<SearchBatch> RunAsync(string folder, string query, bool showHidden, CancellationToken ct)`: first tries the Windows Search index (`Provider=Search.CollatorDSO;Extended Properties="Application=Windows"`, `SELECT System.ItemPathDisplay ... WHERE SCOPE='file:<folder>' AND System.FileName LIKE '%q%'`), and if the folder isn't indexed or the provider fails, falls back to a breadth-first filename scan (case-insensitive substring, skips reparse points and inaccessible folders) — batches of ≤ 200 hits, each hit's `Detail` = "In <parent folder>"; `bool IsIndexed(string folder)`.
Tests: `Scan_FindsNestedMatches` (temp tree, query "report" finds 3 files at different depths, none of the non-matching), `Scan_IsCaseInsensitive`, `Scan_Cancelled_StopsPromptly` (C:\Windows, cancel after first batch → enumeration ends < 2 s), `Search_FallsBackWhenNotIndexed` (temp folder → `Source == "scan"`).

### Task 6: App — places, sidebar, favorites, search UI
**Files:** modify `MainWindow.FileList.cs` (read through `LocationReader`; virtual locations: watcher off except Recycle Bin folders; NotFound handling only for real folders), `MainWindow.Toolbar.cs` (title via `Location.Title`), `MainWindow.PathBar.cs` (virtual → single crumb with its title; zip → crumbs through the archive), `Sidebar/SidebarModel.cs` + `MainWindow.Sidebar.cs` (sections: top Recents, Shared; Favorites from `settings.Favorites`; Locations + Network and Recycle Bin; right-click a favorite → Remove from Favorites / Move Up / Move Down; folder context menu → Add to Favorites), `Settings/BinderSettings.cs` (`List<string>? Favorites`, null = defaults), `MainWindow.Commands.cs` (`TargetFolder` returns null for non-writable locations; Open in a ZIP extracts to temp then opens; Open on a `.zip` file navigates into it; Recycle Bin item menu: Restore, Delete Permanently; background: Empty Recycle Bin; ZIP background: Extract All), search box (toolbar search circle expands into a field; Enter runs `FileSearch` in the current real folder, results stream into the list at `binder:search?…`; Esc clears and returns).
Manual checks: This PC lists drives; Recycle Bin lists a test item, Restore works, Empty asks Windows' confirmation (cancel); a ZIP opens as a folder and a file inside opens; Recents lists recent files; Shared/Network open without hanging; Favorites add/remove/reorder persist; search for a word in obj\demo finds nested files and Enter on a hit opens it.

### Task 7: Docs and gate
- README (places, ZIP, search, favorites), AGENTS (Places notes); suite green; `.\build.ps1`; commit.
