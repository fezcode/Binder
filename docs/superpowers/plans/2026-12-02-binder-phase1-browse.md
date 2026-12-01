# Binder Phase 1 (Browse) Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** A Finder-looking WinUI 3 window that browses the real file system: sidebar, toolbar, list view with expand-in-place, path bar, status line, history, live updates, opening files.

**Architecture:** Two projects plus tests. `Binder.Core` (plain .NET class library, no WinUI) holds the model, formatting, folder reading, shell lookups (icons, type names, known folders) and settings — everything testable. `Binder` (WinUI 3 app) is a thin view over Core. `Binder.Core.Tests` (xUnit) tests Core against temp folders.

**Tech Stack:** C# / .NET 10, WinUI 3, Windows App SDK `1.8.260921001`, xUnit, hand-written P/Invoke + `[ComImport]` (no CsWin32).

**Spec:** `docs/superpowers/specs/2026-12-02-binder-design.md`

## Global Constraints

- Windows 11 only: app `TargetFramework` `net10.0-windows10.0.22621.0`, `TargetPlatformMinVersion` `10.0.22000.0`; no Windows 10 fallbacks.
- `RuntimeIdentifier` `win-x64`, `WindowsPackageType=None`, `WindowsAppSDKSelfContained=true`, `WindowsAppSdkDeploymentManagerInitialize=false`, folder publish (`PublishSingleFile=false`), `IncludeCompiledWinUIResources` target copied from `D:\Workhammer\texticle\Texticle.csproj`.
- `src/Binder/Binder.csproj` `<Version>` is the single version source; start at `0.1.0`. `<Company>Fezcode</Company>`, `<Product>Binder</Product>`.
- Settings live in `%LOCALAPPDATA%\Binder\settings.json`.
- Binder never writes, moves or deletes user files in phase 1 (read-only browsing + opening).
- Folder `Kind` text is `Folder`; folder `Size` text is `--` (from the screenshot).
- Default selection accent `#B8327A` (magenta from the screenshot), user-configurable later.
- Keyboard follows Windows conventions (spec "Keyboard").
- Not an Atlas project: no gobake. Commit locally only; never push without the user asking.

## Review Focus

1. **Access-denied folders** (`C:\System Volume Information`, another user's profile) — navigating or expanding shows an inline "You don't have permission to see this folder" row/message, never a crash. Test: Task 3 `Read_AccessDenied_ReturnsDeniedResult`.
2. **Very large folders** (10,000+ items) — window stays responsive; reading is off the UI thread and cancellable. Test: Task 3 `Read_TenThousandFiles_UnderOneSecond`, `Read_Cancelled_Throws`.
3. **Current folder disappears** (deleted, renamed, USB drive pulled) — Binder moves to the nearest existing parent instead of showing a dead folder. Test: Task 5 `NearestExisting_WalksUpToExistingParent`.
4. **Unusual names** — emoji/surrogate pairs, no extension, leading dot, paths longer than 260 chars. Test: Task 2 `MiddleTruncate_NeverSplitsSurrogatePair`, Task 3 `Read_LongPath_Works`, `Read_NoExtension_KindIsFile`.
5. **Clicking quickly through folders** — a slow earlier folder load never overwrites the folder the user is now in. Test: Task 5 `LatestOnly_DropsSupersededResults`.

---

## File Structure

```
binder/
  Binder.slnx
  .gitignore  nuget.config  LICENSE.txt  README.md  AGENTS.md  properties.piml
  build.ps1  version.ps1                       (adapted from Texticle)
  src/Binder.Core/
    Binder.Core.csproj
    Formatting/SizeFormatter.cs  DateFormatter.cs  NameTruncator.cs  StatusText.cs
    Model/FileEntry.cs  FolderReader.cs  ExpandableTree.cs  SortSpec.cs
    Model/NavigationHistory.cs  Breadcrumb.cs  LatestOnly.cs  Locations.cs
    Shell/NativeMethods.cs  KindProvider.cs  IconProvider.cs  KnownFolders.cs  Launcher.cs
    Sidebar/SidebarModel.cs
    Settings/BinderSettings.cs
    Watching/FolderWatcher.cs
  src/Binder/
    Binder.csproj  app.manifest  App.xaml(.cs)  Assets/Binder.ico
    Theme/BinderTheme.xaml
    MainWindow.xaml  MainWindow.xaml.cs
    MainWindow.Chrome.cs  MainWindow.Sidebar.cs  MainWindow.Toolbar.cs
    MainWindow.FileList.cs  MainWindow.PathBar.cs  MainWindow.Keyboard.cs
    Controls/WindowButtons.xaml(.cs)
    Imaging/IconImages.cs
  tests/Binder.Core.Tests/
    Binder.Core.Tests.csproj  TempTree.cs  (one *Tests.cs per Core file)
```

---

### Task 1: Repository and project skeleton

**Files:** everything at the repo root listed above; `src/Binder.Core/Binder.Core.csproj`; `src/Binder/Binder.csproj`, `app.manifest`, `App.xaml(.cs)`, empty `MainWindow.xaml(.cs)`; `tests/Binder.Core.Tests/Binder.Core.Tests.csproj`, `TempTree.cs`.

**Interfaces:**
- Produces: namespaces `Binder.Core.*` and `Binder`; test helper `TempTree : IDisposable` with `string Root`, `string File(string relPath, int bytes = 0, DateTime? modified = null)`, `string Dir(string relPath)`.

- [ ] **Step 1:** `git init` in `D:\Workhammer\binder`; `.gitignore` = Texticle's plus `dist/`, `bin/`, `obj/`, `*.user`, `.vs/`.
- [ ] **Step 2:** Create `Binder.Core.csproj` (`net10.0-windows10.0.22621.0`, `Nullable` and `ImplicitUsings` enabled, `AllowUnsafeBlocks` true), `Binder.csproj` (copy of Texticle.csproj with the Global Constraints values, references Core, icon `Assets\Binder.ico`), test project via `dotnet new xunit` retargeted to the Core TFM and referencing Core. Add all three to `Binder.slnx`. Copy `nuget.config`, `LICENSE.txt` (MIT, Fezcode), `app.manifest` (rename assembly identity to `Binder.app`).
- [ ] **Step 3:** `App.xaml.cs` opens `MainWindow`, passing `args.Arguments` (a path argument, if any, becomes the start folder later in Task 9).
- [ ] **Step 4:** Adapt `build.ps1` (process name, required files `Binder.exe`, `Binder.dll`, `Binder.pri`, `Assets\Binder.ico`) and `version.ps1` (Binder.csproj only for now; forge.toml is phase 5 — keep the code path, skip when the file is absent). `properties.piml` = `(airlift) true`. `AGENTS.md` = Texticle's adapted, with the RELEASE section marked "phase 5".
- [ ] **Step 5:** Write `TempTree` and one smoke test `TempTree_CreatesFilesWithSizeAndDate`.
- [ ] **Step 6:** Run `dotnet build Binder.slnx -c Debug` → 0 errors; `dotnet test tests/Binder.Core.Tests` → 1 passed; `.\build.ps1` → "Done", and `dist\win-x64\Binder.exe` opens an empty window.
- [ ] **Step 7:** Commit `chore: scaffold Binder solution`.

---

### Task 2: Formatting

**Files:** Create `src/Binder.Core/Formatting/SizeFormatter.cs`, `DateFormatter.cs`, `NameTruncator.cs`, `StatusText.cs`; tests `FormattingTests.cs`.

**Interfaces:**
- Produces:
  - `static string SizeFormatter.Item(long? bytes, bool isFolder, CultureInfo c)`
  - `static string SizeFormatter.FreeSpace(long bytes, CultureInfo c)`
  - `static string DateFormatter.Modified(DateTime local, DateTime now, CultureInfo c)`
  - `static string NameTruncator.MiddleTruncate(string name, double maxWidth, Func<string,double> measure)`
  - `static string StatusText.Build(int selected, int total, long? freeBytes, CultureInfo c)`

Rules (decimal units, like Finder): `< 1000` → `"N bytes"` (`"1 byte"`, `"Zero bytes"` for 0); KB rounded to whole number; MB/GB/TB one decimal; free space always two decimals. Dates: today → `"Today at HH:mm"`, yesterday → `"Yesterday at HH:mm"`, otherwise `"d MMM yyyy 'at' HH:mm"` with the culture's month names and time pattern. Truncation keeps the extension and cuts from the middle with `…`, tries the tail-heavy split so the end stays visible.

- [ ] **Step 1: Failing tests** (use `CultureInfo.GetCultureInfo("en-GB")` unless noted):

```csharp
Assert.Equal("449 bytes", SizeFormatter.Item(449, false, gb));
Assert.Equal("24 KB",     SizeFormatter.Item(24_300, false, gb));
Assert.Equal("1,2 MB",    SizeFormatter.Item(1_200_000, false, tr)); // tr-TR
Assert.Equal("--",        SizeFormatter.Item(null, true, gb));
Assert.Equal("431,05 GB", SizeFormatter.FreeSpace(431_050_000_000, tr));
var now = new DateTime(2026,11,30,10,52,0);
Assert.Equal("23 Nov 2026 at 12:56", DateFormatter.Modified(new(2026,11,23,12,56,0), now, gb));
Assert.Equal("Today at 09:15",       DateFormatter.Modified(new(2026,11,30,9,15,0), now, gb));
Assert.Equal("Yesterday at 23:59",   DateFormatter.Modified(new(2026,11,29,23,59,0), now, gb));
Func<string,double> len = s => s.Length;
Assert.Equal("request-and-failure-logs.json", NameTruncator.MiddleTruncate("request-and-failure-logs.json", 40, len));
var cut = NameTruncator.MiddleTruncate("request-and-failure-logs-page2.json", 22, len);
Assert.True(cut.Length <= 22); Assert.Contains("…", cut); Assert.EndsWith("page2.json", cut);
// MiddleTruncate_NeverSplitsSurrogatePair
var emoji = NameTruncator.MiddleTruncate("😀😀😀😀😀😀😀😀😀😀😀😀.txt", 9, len);
Assert.DoesNotContain(emoji, ch => char.IsSurrogate(ch) && !IsPairedAt(emoji, ch));
Assert.Equal("1 of 66 selected, 431,05 GB available", StatusText.Build(1, 66, 431_050_000_000, tr));
Assert.Equal("66 items, 431,05 GB available",         StatusText.Build(0, 66, 431_050_000_000, tr));
Assert.Equal("1 item",                                StatusText.Build(0, 1, null, gb));
```

- [ ] **Step 2:** `dotnet test tests/Binder.Core.Tests --filter Formatting` → FAIL (types missing).
- [ ] **Step 3:** Implement the five methods. Truncation: binary search on the number of kept characters (text elements via `StringInfo`), split kept count ~40% head / 60% tail.
- [ ] **Step 4:** Re-run → all pass.
- [ ] **Step 5:** Commit `feat(core): Finder-style size, date, name and status formatting`.

---

### Task 3: Reading folders, kinds and icons

**Files:** Create `Model/FileEntry.cs`, `Model/FolderReader.cs`, `Shell/NativeMethods.cs`, `Shell/KindProvider.cs`, `Shell/IconProvider.cs`; tests `FolderReaderTests.cs`, `ShellTests.cs`.

**Interfaces:**
- Produces:
  - `sealed record FileEntry(string Path, string Name, bool IsFolder, long? Size, DateTime Modified, string Kind, bool IsHidden)`
  - `sealed record ReadResult(IReadOnlyList<FileEntry> Entries, ReadStatus Status)`; `enum ReadStatus { Ok, AccessDenied, NotFound }`
  - `sealed class FolderReader(IKindProvider kinds)` with `Task<ReadResult> ReadAsync(string folder, bool showHidden, CancellationToken ct)` — runs on the thread pool.
  - `interface IKindProvider { string KindOf(string name, bool isFolder); }`; `sealed class KindProvider : IKindProvider` — `SHGetFileInfo` with `SHGFI_TYPENAME | SHGFI_USEFILEATTRIBUTES`, cached per lower-cased extension; folders → `"Folder"`; no extension → `"File"`.
  - `sealed record IconImage(int Width, int Height, byte[] Bgra)` (premultiplied BGRA)
  - `sealed class IconProvider` with `IconImage Get(string path, bool isFolder, int sizePx)` — `IShellItemImageFactory.GetImage(SIIGBF_ICONONLY)`; cache key = extension for ordinary files, full path for `.exe .lnk .ico .url` and for folders that have a `desktop.ini`; plain folders share one cache entry. Thread-safe; must be called from an STA or MTA background thread (not the UI thread).

- [ ] **Step 1: Failing tests:**

```csharp
// Read_ListsFilesAndFolders
using var t = new TempTree(); t.Dir("PROJ-400"); t.File("monitor.json", 1024);
var r = await new FolderReader(new KindProvider()).ReadAsync(t.Root, false, default);
Assert.Equal(ReadStatus.Ok, r.Status);
var f = r.Entries.Single(e => e.Name == "monitor.json");
Assert.Equal(1024, f.Size); Assert.False(f.IsFolder); Assert.False(string.IsNullOrEmpty(f.Kind));
Assert.Equal("Folder", r.Entries.Single(e => e.Name == "PROJ-400").Kind);
Assert.Null(r.Entries.Single(e => e.Name == "PROJ-400").Size);
// Read_HidesHiddenUnlessAsked  (set FileAttributes.Hidden on one file; showHidden false → absent, true → present with IsHidden)
// Read_AccessDenied_ReturnsDeniedResult (deny ListDirectory to current user via DirectorySecurity; restore ACL in finally)
Assert.Equal(ReadStatus.AccessDenied, r.Status); Assert.Empty(r.Entries);
// Read_Missing_ReturnsNotFound
// Read_LongPath_Works  (nest dirs until path length > 300, put one file there, read it)
// Read_NoExtension_KindIsFile → Assert.Equal("File", entry.Kind)
// Read_TenThousandFiles_UnderOneSecond (create 10_000 empty files; Stopwatch < 1000 ms on second, warm read)
// Read_Cancelled_Throws → await Assert.ThrowsAnyAsync<OperationCanceledException>(...) with pre-cancelled token
// Icon_ReturnsNonEmptyBitmap
var icon = new IconProvider().Get(Path.Combine(t.Root, "monitor.json"), false, 32);
Assert.Equal(32, icon.Width); Assert.Equal(32 * 32 * 4, icon.Bgra.Length);
// Icon_SameExtensionIsCached → ReferenceEquals(Get(a.txt), Get(b.txt))
```

- [ ] **Step 2:** Run `--filter "FolderReader|Shell"` → FAIL.
- [ ] **Step 3:** Implement. `FolderReader` uses `new DirectoryInfo(folder).EnumerateFileSystemInfos("*", new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = showHidden ? 0 : FileAttributes.Hidden | FileAttributes.System, ReturnSpecialDirectories = false })`; map `UnauthorizedAccessException` on the folder itself to `AccessDenied`, `DirectoryNotFoundException` to `NotFound`; check `ct` every 256 entries. Interop declarations (`SHGetFileInfoW`, `SHCreateItemFromParsingName`, `IShellItemImageFactory`, `DeleteObject`, `GetObject`, `GetDIBits`) go in `NativeMethods.cs`.
- [ ] **Step 4:** Re-run → all pass.
- [ ] **Step 5:** Commit `feat(core): folder reading with shell kinds and icons`.

---

### Task 4: Expandable tree and sorting

**Files:** Create `Model/SortSpec.cs`, `Model/ExpandableTree.cs`; tests `ExpandableTreeTests.cs`.

**Interfaces:**
- Consumes: `FileEntry` (Task 3).
- Produces:
  - `enum SortColumn { Name, Modified, Size, Kind }`; `sealed record SortSpec(SortColumn Column, bool Ascending)` with `static SortSpec Default = new(SortColumn.Name, true)`.
  - `sealed record TreeRow(FileEntry Entry, int Depth, bool IsExpanded, RowNote Note)`; `enum RowNote { None, Loading, AccessDenied, Empty }` (a note row is a placeholder child shown under an expanded folder).
  - `sealed class ExpandableTree` with `void SetRoot(IReadOnlyList<FileEntry>)`, `void Expand(string folderPath)` (marks expanded, shows a `Loading` note until children arrive), `void SetChildren(string folderPath, ReadResult result)`, `void Collapse(string folderPath)`, `void Sort(SortSpec)`, `IReadOnlyList<TreeRow> Rows`, `IReadOnlyCollection<string> ExpandedPaths`, `event Action? RowsChanged`.

Sorting: folders always on top within each level (Windows convention); Name uses `StrCmpLogicalW` (natural order, like Explorer); ties on other columns fall back to Name; children sort with the same spec. Collapsing a folder keeps its children cached and its expanded descendants remembered (Finder behaviour), so re-expanding restores them without re-reading.

- [ ] **Step 1: Failing tests:**

```csharp
// Rows_FolderOnTop_NaturalOrder: entries "file10.txt","file2.txt","B-dir"(folder) → Rows names == ["B-dir","file2.txt","file10.txt"]
// Expand_ShowsLoadingThenChildren: Expand("…\\B-dir") → row 1 is Depth 1 Note Loading; SetChildren(...) → children at Depth 1, IsExpanded true on B-dir
// Expand_AccessDenied_ShowsNoteRow: SetChildren with Status AccessDenied → single child row Note AccessDenied
// Expand_EmptyFolder_ShowsEmptyNote
// Collapse_HidesChildren_ReexpandRestoresNestedExpansion
// Sort_BySizeDescending_FoldersStillOnTop
// Sort_AppliesToChildren
// SetRoot_KeepsExpansionForPathsThatStillExist (used by live refresh)
```

- [ ] **Step 2:** Run → FAIL. **Step 3:** Implement (children cache `Dictionary<string, ReadResult>` keyed case-insensitively; `Rows` rebuilt by depth-first walk). **Step 4:** Run → pass.
- [ ] **Step 5:** Commit `feat(core): expandable sorted file tree`.

---

### Task 5: Navigation, breadcrumbs, locations

**Files:** Create `Model/NavigationHistory.cs`, `Model/Breadcrumb.cs`, `Model/LatestOnly.cs`, `Model/Locations.cs`; tests `NavigationTests.cs`.

**Interfaces:**
- Produces:
  - `sealed class NavigationHistory` — `void Navigate(string path)` (clears forward; ignores navigating to the current path), `string? Current`, `bool CanGoBack`, `bool CanGoForward`, `string GoBack()`, `string GoForward()`.
  - `sealed record Crumb(string Name, string Path, bool IsDrive)`; `static IReadOnlyList<Crumb> Breadcrumb.Build(string folder, string? selectedFile, Func<string,string> driveLabel)` — drive crumb named `driveLabel("C:\\")` (app passes `"<VolumeLabel or Local Disk> (C:)"`), selected file appended as the last crumb.
  - `sealed class LatestOnly` — `CancellationToken Begin()` cancels the previous token and returns a new one; `bool IsCurrent(CancellationToken)`.
  - `static class Locations` — `string NearestExisting(string path)` (walks up; returns the drive root, or `UserProfile` if the drive itself is gone); `string? TryNormalize(string userInput)` (expands `%VARS%`, trims quotes, resolves relative to nothing → null, returns the full path if the directory exists).

- [ ] **Step 1: Failing tests:**

```csharp
// History_BackForward: Navigate A,B,C; GoBack()==B; GoBack()==A; GoForward()==B; Navigate D → CanGoForward false
// History_IgnoresSamePath
// Breadcrumb_ForFolderAndFile:
var c = Breadcrumb.Build(@"D:\Workhammer\binder", @"D:\Workhammer\binder\a.txt", _ => "Data (D:)");
Assert.Equal(new[]{"Data (D:)","Workhammer","binder","a.txt"}, c.Select(x => x.Name));
Assert.Equal(@"D:\Workhammer", c[1].Path); Assert.True(c[0].IsDrive);
// LatestOnly_DropsSupersededResults: t1 = Begin(); t2 = Begin(); IsCurrent(t1)==false; t1.IsCancellationRequested; IsCurrent(t2)
// NearestExisting_WalksUpToExistingParent: temp\a\b\c where only temp\a exists → temp\a
// TryNormalize_ExpandsEnvVars: "%TEMP%" → Path.GetTempPath() trimmed; "\"C:\\Windows\"" → "C:\\Windows"; "nope:\\x" → null
```

- [ ] **Step 2:** Run → FAIL. **Step 3:** Implement. **Step 4:** Run → pass.
- [ ] **Step 5:** Commit `feat(core): history, breadcrumbs, location helpers`.

---

### Task 6: Sidebar model, known folders, settings, launcher, watcher

**Files:** Create `Shell/KnownFolders.cs`, `Shell/Launcher.cs`, `Sidebar/SidebarModel.cs`, `Settings/BinderSettings.cs`, `Watching/FolderWatcher.cs`; tests `SidebarTests.cs`, `SettingsTests.cs`, `WatcherTests.cs`.

**Interfaces:**
- Produces:
  - `static class KnownFolders` — `string Desktop, Documents, Downloads, Programs, Home` (via `SHGetKnownFolderPath`; `Programs` = `FOLDERID_Programs`), `string? OneDrive` (env `OneDrive`, null if missing/nonexistent).
  - `enum SidebarIcon { Applications, Desktop, Documents, Downloads, Cloud, Home, Drive, RemovableDrive }`; `sealed record SidebarItem(string Title, string Path, SidebarIcon Icon)`; `sealed record SidebarSection(string Title, IReadOnlyList<SidebarItem> Items)`; `static IReadOnlyList<SidebarSection> SidebarModel.Build(IEnumerable<DriveInfo> drives)`.
    Phase 1 sections: **Favorites** (Applications, Desktop, Documents, Downloads); **Locations** (OneDrive if present, Home titled `Environment.UserName`, then each *ready* drive titled `"<label or Local Disk> (C:)"`, removable drives with `RemovableDrive`). Recents, Shared, Network and Recycle Bin arrive in phase 3.
  - `enum WindowButtonsPosition { Left, Right }`; `sealed class BinderSettings` with `WindowButtonsPosition WindowButtons = Left`, `string Accent = "#B8327A"`, `bool ShowHidden = false`, `SortSpec Sort = SortSpec.Default`, `double[] ColumnWidths = [480, 340, 180, 220]` (Name, Date Modified, Size, Kind, at 100% scale), `string? LastFolder`, `int[]? WindowBounds`; `static BinderSettings Load(string file)` (missing or corrupt → defaults, never throws); `void Save(string file)` (write temp + `File.Move` overwrite); `static string DefaultFile` = `%LOCALAPPDATA%\Binder\settings.json`.
  - `static class Launcher` — `void Open(string path)` (`Process.Start` with `UseShellExecute = true`, `WorkingDirectory` = file's folder); `void OpenWith(string path)` (`rundll32 shell32.dll,OpenAs_RunDLL`), errors surface as a returned `string? error`, not exceptions.
  - `sealed class FolderWatcher : IDisposable` — `FolderWatcher(TimeSpan debounce)`, `event Action? Changed` raised once per burst after `debounce` (app uses 150 ms), `void Watch(IEnumerable<string> folders)` to replace the watched set (current folder + expanded folders, non-recursive each); also raises `Changed` when a watched folder itself is deleted.

- [ ] **Step 1: Failing tests:**

```csharp
// Sidebar_HasFavoritesAndLocations: titles of section 0 == ["Applications","Desktop","Documents","Downloads"]; section 1 contains Environment.UserName and an item whose Path == "C:\\"
// Sidebar_SkipsNotReadyDrives (pass a fake list via an overload Build(IEnumerable<(string root, string? label, bool ready, bool removable)>))
// Settings_RoundTrip: change WindowButtons=Right, Accent, Sort → Save → Load → equal
// Settings_CorruptFile_ReturnsDefaults: write "{not json" → Load().WindowButtons == Left
// Watcher_CoalescesBurst: create 20 files in 50 ms → Changed raised exactly once within 1 s
// Watcher_WatchedFolderDeleted_RaisesChanged
```

- [ ] **Step 2:** Run → FAIL. **Step 3:** Implement (`System.Text.Json`, enums as strings). **Step 4:** Run → pass.
- [ ] **Step 5:** Commit `feat(core): sidebar, settings, launcher, folder watcher`.

---

### Task 7: Window frame, theme and window buttons

**Files:** Create `src/Binder/Theme/BinderTheme.xaml`, `Controls/WindowButtons.xaml(.cs)`, `MainWindow.Chrome.cs`; modify `App.xaml`, `MainWindow.xaml`.

**Interfaces:**
- Consumes: `BinderSettings` (Task 6).
- Produces: `MainWindow.ApplyWindowButtonsPosition(WindowButtonsPosition)`; XAML named regions `SidebarHost`, `ToolbarHost`, `ListHost`, `PathBarHost`, `StatusHost`, `LeftButtonsSlot` (top of sidebar), `RightButtonsSlot` (end of toolbar), `DragRegions`.

Look (theme resources, dark; light variants follow the system theme with the same structure):
`WindowBackground #1C1C1E`, `SidebarBackground #262628` at 0.85 opacity over acrylic, corner radius 14 (window) / 12 (sidebar inset 10 px), `PillBackground #2C2C2E` radius 22, `RowBand #252527` on odd rows, radius 6, `PrimaryText #EBEBF0`, `SecondaryText #98989F`, `HeaderText #A1A1A6`, `Accent #B8327A` (from settings). Font Segoe UI Variable Text 13 for rows, 13 semibold for section headers, 15 bold for the folder title. Row height 24, sidebar row height 32.

Window buttons: three 12 px circles, 8 px apart — close `#FF5F57`, minimize `#FEBC2E`, maximize `#28C840`; glyphs (×, −, ⤢) appear on hover of the group; grey `#4A4A4D` when the window is inactive.

- [ ] **Step 1:** Frameless window like Texticle `ConfigureChrome` (`ExtendsContentIntoTitleBar`, collapsed title bar, rounded corners via `DwmSetWindowAttribute(33, 2)`, `DesktopAcrylicController` backdrop with `#1C1C1E` tint). Minimum size 640×400.
- [ ] **Step 2:** Caption/drag areas: use `InputNonClientPointerSource.GetForWindowId(AppWindow.Id)` — `SetRegionRects(NonClientRegionKind.Caption, …)` for empty toolbar/sidebar-top space, and `NonClientRegionKind.Maximize` / `Minimize` / `Close` rects over the three circles so Windows shows **snap layouts on hover of the green button** and handles double-click/Aero snap. Recompute rects on `SizeChanged`, DPI change and position change. If `Maximize` region does not produce the snap flyout on the test machine, fall back to subclassing the HWND and returning `HTMAXBUTTON` from `WM_NCHITTEST` over the green circle; record which path worked in `AGENTS.md`.
- [ ] **Step 3:** `ApplyWindowButtonsPosition` moves the `WindowButtons` control between `LeftButtonsSlot` and `RightButtonsSlot`, collapses the empty slot so the sidebar/toolbar reclaim the space, recomputes non-client rects, saves settings. Exposed in the toolbar ⋯ menu as "Window Buttons ▸ Left / Right" (the full settings dialog is phase 4).
- [ ] **Step 4: Manual check** — `dotnet run --project src/Binder`: dark rounded window; hover green → snap layout flyout; double-click top bar → maximize/restore; drag by toolbar empty space; ⋯ → Window Buttons → Right moves the circles to the top-right immediately and survives a restart; inactive window greys the circles.
- [ ] **Step 5:** Commit `feat(app): Finder-style frame with movable window buttons`.

---

### Task 8: Sidebar and toolbar

**Files:** Create `MainWindow.Sidebar.cs`, `MainWindow.Toolbar.cs`, `Imaging/IconImages.cs`; modify `MainWindow.xaml`.

**Interfaces:**
- Consumes: `SidebarModel.Build`, `NavigationHistory`, `IconProvider`.
- Produces: `MainWindow.NavigateTo(string folder, bool addToHistory = true)` (implemented in Task 9; Task 8 wires calls to it); `static ImageSource IconImages.ToImageSource(IconImage)` (`WriteableBitmap`, cached by `IconImage` reference).

- [ ] **Step 1:** Sidebar: `ListView` per section, section headers in `SecondaryText` semibold 12, items = Fluent outline glyph (Segoe Fluent Icons; mapping: Applications `\uE71D`, Desktop `\uE7F4`, Documents `\uE8A5`, Downloads `\uE896`, Cloud `\uE753`, Home `\uE80F`, Drive `\uEDA2`, RemovableDrive `\uE88E`) + title in `PrimaryText` 14. Selected item = subtle `#3A3A3C` rounded highlight (not accent). The item whose path is the current folder is highlighted. Drives list refreshes on `WM_DEVICECHANGE` (or a 3 s `DriveInfo` poll if the message route is awkward). Sidebar width 220, user-resizable 160–320, saved later with settings.
- [ ] **Step 2:** Toolbar pills (left to right, as in the screenshot): back/forward pill (disabled state when `CanGoBack/CanGoForward` false); folder icon + folder name (15 bold, upper-case not applied — show the real name); list-options pill (sort menu: Name, Date Modified, Size, Kind + Ascending/Descending) ; view pill (List only enabled; Icons/Columns/Gallery shown disabled with "Coming later"); action pill (Share, Tags disabled until phase 4; ⋯ menu: Show Hidden Files toggle, Window Buttons ▸, Copy Path, Open in Terminal); search circle (disabled until phase 3).
- [ ] **Step 3:** "Go to folder": clicking the folder title or **Ctrl+L** turns the title into a text box prefilled with the full path; Enter → `Locations.TryNormalize` → navigate, invalid → shake + red outline; Esc cancels. *(Planner's addition: Explorer users rely on typing paths; the spec did not list it.)*
- [ ] **Step 4: Manual check** — sidebar shows Favorites and Locations with real drives; clicking each navigates (title changes); back/forward enable correctly; Ctrl+L to `%TEMP%` works; a USB stick appears/disappears within 3 s.
- [ ] **Step 5:** Commit `feat(app): sidebar and toolbar`.

---

### Task 9: File list, path bar, status line, keyboard

**Files:** Create `MainWindow.FileList.cs`, `MainWindow.PathBar.cs`, `MainWindow.Keyboard.cs`; modify `MainWindow.xaml`, `MainWindow.xaml.cs`.

**Interfaces:**
- Consumes: `FolderReader`, `ExpandableTree`, `SortSpec`, `LatestOnly`, `Locations.NearestExisting`, `Breadcrumb`, `StatusText`, `SizeFormatter`, `DateFormatter`, `NameTruncator`, `FolderWatcher`, `Launcher`, `BinderSettings`.
- Produces: `NavigateTo(string folder, bool addToHistory = true)`.

Behaviour:
- **NavigateTo:** `LatestOnly.Begin()` → `ReadAsync` off-thread → on completion, if `IsCurrent`, `tree.SetRoot`, update title/sidebar highlight/path bar/status, re-point the watcher, save `LastFolder`. `NotFound` → navigate to `Locations.NearestExisting`. `AccessDenied` → centered message "You don't have permission to see this folder." Start folder: command-line path argument, else `LastFolder` if it exists, else Home.
- **List:** header row (Name with sort chevron, Date Modified, Size, Kind) with draggable column splitters, widths from settings; clicking a header sorts / toggles direction and saves `Sort`. Virtualized `ListView` bound to an `ObservableCollection` that is updated by diffing `tree.Rows` (insert/remove ranges, never reset, so scroll position and selection survive expand/collapse and live refresh). Row = 20 px indent per depth, disclosure chevron for folders (rotates 90° in 120 ms), 16 px icon (loaded async via `IconProvider` on a background thread, placeholder generic icon until then), name middle-truncated to the column width (re-truncated on column resize), date, right-aligned size, kind. Odd rows `RowBand`; selected rows accent pill with white text, spanning all columns with 8 px side margins. Note rows (`Loading`/`AccessDenied`/`Empty`) render as italic `SecondaryText` at the child depth.
- **Expand:** click chevron or → expands (reads children with the same reader, `ExpandableTree.Expand` → `SetChildren`); ← collapses, or moves to parent row; Alt+click chevron expands all descendants one level at a time up to 3 levels deep.
- **Open:** double-click / Enter: folder → `NavigateTo`; file → `Launcher.Open` (error → small toast-style banner at the bottom of the list, auto-hides after 4 s).
- **Live refresh:** watcher `Changed` → re-read current folder and each expanded folder, `SetRoot`/`SetChildren`, keep selection by path; if the current folder is gone → `NearestExisting`.
- **Path bar:** `Breadcrumb.Build(current, selectedFile)` rendered as icon + name segments with `›` separators in `SecondaryText`; segments shrink with ellipsis from the left-most non-drive segment when space runs out (like the screenshot "username›", "CodeVa›"); click a segment → navigate.
- **Status line:** centered, `StatusText.Build(selectedCount, rows.Count(r => r.Note == None), DriveInfo(current).AvailableFreeSpace)`.
- **Keyboard (Windows conventions):** Enter open, Alt+←/→ and mouse back/forward buttons history, Backspace back, Alt+↑ parent, →/← expand/collapse, Ctrl+A select all, Shift/Ctrl multi-select, type-to-select (prefix match within 1 s), Ctrl+L go to folder, F5 refresh, Ctrl+Shift+. toggle hidden files. (Copy/paste/rename/delete are phase 2.)

- [ ] **Step 1:** Implement list + navigation + open.
- [ ] **Step 2:** Implement expand/collapse, diffing, icons, truncation.
- [ ] **Step 3:** Implement watcher refresh, path bar, status line, keyboard.
- [ ] **Step 4: Run all Core tests** — `dotnet test tests/Binder.Core.Tests` → all pass.
- [ ] **Step 5: Manual check against the screenshot** (side by side at 100% scale): open a folder like the screenshot's `Documents` with subfolders; expand two folders; select a file → magenta pill, path bar ends with the file, status "1 of N selected, X GB available"; sort by Size and Date; open `C:\Windows\System32` (≈5,000 items) — scrolling stays smooth; open `C:\System Volume Information` → permission message; create a file in Explorer in the open folder → appears within 1 s; delete the open folder from Explorer → Binder moves to the parent; `.\build.ps1` then run `dist\win-x64\Binder.exe "C:\Users"` opens at `C:\Users`.
- [ ] **Step 6:** Commit `feat(app): file list, path bar, status line, keyboard`.

---

### Task 10: README and user test gate

**Files:** Create `README.md` (banner image `Assets/banner.png` placeholder generated from a screenshot of Binder, short description, build instructions `.\build.ps1`, phase status), `Assets/Binder.ico` (final app icon: magenta folder on dark rounded square, 16/24/32/48/256).

- [ ] **Step 1:** Write README and icon; `.\build.ps1` → Done.
- [ ] **Step 2:** Commit `docs: README and app icon`.
- [ ] **Step 3:** Hand `dist\win-x64\Binder.exe` to the user to test phase 1. Do not start phase 2 until they confirm.

---

## Later phases (outline — each gets its own detailed plan after the previous phase is tested)

- **Phase 2 — Operate:** `Binder.Core/Operations` wrapping `IFileOperation` (copy, move, rename, new folder/file, delete with `FOFX_RECYCLEONDELETE`, Shift+Delete permanent with confirm) with `IFileOperationProgressSink`; pre-scan for name clashes → Binder's Replace / Skip / Keep both (apply-to-all, merge folders) prompt, stock Windows prompt allowed for clashes that appear mid-operation; Binder progress panel; undo/redo stack for Binder's own operations; clipboard (`CF_HDROP` + preferred drop effect) interoperable with Explorer; OLE drag and drop in/out; Finder-style context menu + "More options" → native `IContextMenu`; Open With; Compress to ZIP; Copy Path.
- **Phase 3 — Find & places:** navigation model widened from paths to shell items/PIDLs (`Location` abstraction over `FileSystem` and `Shell` locations); This PC, Network, Recycle Bin view (restore/empty), ZIP-as-folder, phones; sidebar Recents (Windows Recent folder), Shared (this PC's network shares), Network, Recycle Bin; favorites pin/unpin/reorder; Windows Search index query with background filename scan fallback; Properties.
- **Phase 4 — Views & polish:** Icons, Columns, Gallery views; Space quick preview (preview handlers); tags (NTFS alternate data stream); Share (Windows share sheet); tabs; settings dialog (window buttons position, accent, hidden files, default file manager); opt-in default-file-manager mode: HKCU Folder/Directory `open` verb, start-at-login background process with tray icon catching Win+E, restore-Explorer switch and `--restore-explorer` command.
- **Phase 5 — Ship:** `forge.toml` (`com.fezcode.binder`, `%LOCALAPPDATA%\Programs\Binder`), `installer.ps1`, uninstall restores Explorer (Forge feature check, else `--restore-explorer`), Airlift workflow, RELEASE flow in `AGENTS.md`.
