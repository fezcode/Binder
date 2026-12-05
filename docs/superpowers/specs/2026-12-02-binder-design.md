# Binder — design

Date: 2026-12-02
Status: approved 2026-12-02

## Intent

Binder is a Windows file manager meant to **fully replace File Explorer** for
daily use. Its look copies the macOS Finder window in the reference screenshot
(a Finder screenshot): dark, rounded,
a floating sidebar, pill-shaped toolbar groups, a list view with disclosure
triangles, alternating row bands, a magenta selection pill, a breadcrumb path bar
and a centered status line.

It is a sibling of Texticle (`D:\Workhammer\texticle`) and is built the same way;
Texticle supplies the **build/ship machinery only**, not the look.

## Goals

- Everything a person does in File Explorer day to day can be done in Binder:
  browse, open, copy/cut/paste, move, rename, delete (to Recycle Bin) with undo,
  new folder / new file, drag and drop (inside Binder and to/from other apps),
  properties, search, open with, the full Windows context menu, drives,
  network locations, Recycle Bin, ZIP folders.
- The window matches the reference screenshot closely (see Look).
- File operations are as safe and correct as Explorer's, because Windows does
  the actual work.

## Non-goals (v1)

- Cloud sync logic of its own (OneDrive appears as a folder; Windows syncs it).
- A plugin system.
- macOS-only concepts with no Windows meaning (AirDrop as such, Finder tags
  synced with anything else).

## Anti-goals

- Losing or corrupting files. Binder never implements its own copy/move/delete
  byte-shuffling; it hands the work to the Windows shell.
- A pretty shell that is slower than Explorer: opening a 10,000-item folder must
  stay responsive (virtualized list, background enumeration, icons loaded lazily).
- Hijacking the system without consent: becoming the default file manager is
  opt-in and reversible.

## Constraints (from Texticle)

- **Windows 11 only** (user decided): set the minimum OS to Windows 11 (build
  22000); no Windows 10 fallbacks.
- WinUI 3, C# / .NET 10 (`net10.0-windows10.0.22621.0` or newer),
  Windows App SDK 1.8 (`1.8.260921001`), `win-x64`.
- Unpackaged (`WindowsPackageType=None`), self-contained
  (`WindowsAppSDKSelfContained=true`), folder publish (not single-file), with the
  same `IncludeCompiledWinUIResources` publish target.
- Same scaffolding, copied and renamed from Texticle: `Binder.csproj` `<Version>`
  as the single version source, `version.ps1`, `build.ps1`, `installer.ps1`,
  `forge.toml` (Forge ID `com.fezcode.binder`, install to
  `%LOCALAPPDATA%\Programs\Binder`), `nuget.config`, `app.manifest`,
  `properties.piml` with `(airlift) true`, `AGENTS.md` with the same RELEASE flow,
  `.github/workflows/airlift.yml`, MIT `LICENSE.txt`, README with banner.
- Settings in `%APPDATA%\fezcode\Binder` (moved from `%LOCALAPPDATA%\Binder` before 0.1.1).
- Not an Atlas project: no gobake, no atlas.hub sync.

## Approaches considered

- **A. Windows shell for everything** — `IFileOperation`, native `IContextMenu`,
  native progress/conflict dialogs. Most correct, but those parts look like stock
  Windows, breaking the Finder look.
- **B. Pure .NET** — `System.IO` for all operations, own menus and dialogs. Fully
  on-look, but no third-party context-menu entries, no real Recycle Bin / virtual
  folders / ZIP-as-folder, and homemade copy/delete is a data-loss risk.
- **C. Hybrid — chosen.** Binder draws everything visible in the Finder style;
  the Windows shell does the work underneath. Chosen because it keeps the look
  without betting the user's files on homemade file-operation code.

## How it works (decided)

### Shell layer (underneath)

- **Navigation model is shell items, not paths.** Folders are `IShellItem` /
  PIDLs so This PC, Network, Recycle Bin, libraries, ZIPs and phones work like
  ordinary folders. Real file-system folders additionally use fast .NET
  enumeration where that is quicker; both feed the same item model.
- **File operations** go through `IFileOperation` with Binder's own progress
  sink (`IFileOperationProgressSink`) and with the shell's UI suppressed
  (`FOF_SILENT | FOFX_NOMINIMIZEBOX` etc.), so Binder shows its own progress
  and conflict UI. Delete uses `FOFX_RECYCLEONDELETE`; Shift+Delete is
  permanent with a Binder confirmation.
- **Conflicts (user decided):** before a copy/move starts, Binder scans the
  destination for name clashes and shows its own Finder-style prompt
  (Replace / Skip / Keep both, "apply to all", merge for folders), then
  passes the resolved per-item plan to `IFileOperation`. If a new clash
  appears during the operation (another app created a file), the stock
  Windows conflict prompt is allowed to appear for that case, so nothing is
  ever overwritten silently. Undo (Ctrl+Z) covers Binder's own
  last operations (rename, move, copy, new, delete-to-bin-restore).
- **Icons and type names** come from the shell (`SHGetFileInfo` /
  `IShellItemImageFactory`), cached per extension, thumbnails for images/video
  loaded lazily. The Kind column uses the shell's type name ("Text Document").
- **Context menu:** Binder's own Finder-style menu with the common actions
  (Open, Open With ▸, Copy, Cut, Paste, Duplicate, Rename, Move to Recycle Bin,
  Compress to ZIP, Copy Path, Get Info/Properties, New Folder). The last item,
  **"More options"**, shows the real Windows `IContextMenu` for the selection.
- **Drag and drop** uses OLE data objects so dragging to and from Explorer,
  desktop, browsers and other apps works.
- **Search** uses the Windows Search index for indexed locations, with a
  background filename scan of the current folder tree as a fallback.
- **Watching:** the current folder updates live (file-system / shell change
  notifications).

### Look (on top) — matches the screenshot

- **Window:** frameless, rounded corners, dark. Red/yellow/green circle window
  buttons top-left in the sidebar (close / minimize / maximize), keeping
  Windows behaviour: snap layouts on hover of the green button, double-click
  title area to maximize, Aero snap.
  **Button position is a setting (user asked):** top-left in the sidebar
  (default, as in the screenshot) or top-right at the end of the toolbar
  (Windows-style placement). Changing it applies immediately and the toolbar
  and sidebar make room accordingly. The setting lives in phase 1, since it
  shapes the window frame.
- **Sidebar:** floating rounded panel. Sections and Windows mapping:
  - *(top)* Recents (system-wide recent items from Windows' Recent folder, so
    it is full from day one), Shared (folders this PC shares on the network,
    phase 3).
  - *Favorites:* Applications (Start menu programs folder), Desktop,
    Documents, Downloads; user can pin/unpin/reorder folders by dragging.
  - *Locations:* OneDrive (if present), Home (user folder, labelled with the
    user name), each drive (C:, D:… with label), Network, Recycle Bin.
- **Toolbar:** back/forward pill, current folder icon + name, list-options
  pill (sort/group), view pill (List / Icons / Columns / Gallery), action pill
  (Share via Windows share sheet, Tags, More ⋯), search button that expands
  into a field.
- **List view (first-class):** columns Name (with disclosure triangles to
  expand folders in place), Date Modified ("23 Nov 2026 at 12:56"), Size
  ("449 bytes", "24 KB", "--" for folders), Kind; sortable headers with a
  chevron; resizable/reorderable columns; alternating rounded row bands;
  magenta rounded selection pill (accent configurable, default magenta from the
  screenshot); middle-truncation of long names ("request-and-f…s-page2.json").
- **Path bar:** bottom breadcrumb with icons, each segment clickable,
  segments compress when space is short.
- **Status line:** "1 of 66 selected, 431,05 GB available" — numbers in the
  user's locale.
- Dark theme first; light theme follows Windows setting.

### Keyboard (Windows conventions, not Mac)

Enter opens, F2 renames, Delete recycles, Ctrl+C/X/V, Ctrl+Z/Y, Ctrl+A,
Ctrl+Shift+N new folder, Alt+←/→ back/forward, Alt+↑ parent, Backspace back,
Ctrl+F search, Space quick preview (later phase), → / ← expand/collapse in list,
type-to-select.

### Replacing Explorer

Settings has an opt-in **"Make Binder the default file manager"** (off by
default; user decided the full version):

- Registers Binder for folder opens from other apps (the Folder/Directory
  `open` verb under HKCU).
- Starts Binder at login as a background process with a tray icon. It catches
  Win+E and opens windows instantly (which also hides WinUI's cold start).
  Closing the last window keeps the background process; the tray menu can quit it.
- An equal **restore Explorer** switch undoes all of it. The uninstaller must
  restore Explorer too. The builder must check whether Forge can run an
  uninstall step; if not, Binder ships a `--restore-explorer` command the
  uninstaller runs, or Forge gets that feature.
- The builder decides, after testing, which virtual places (This PC, Recycle
  Bin, Control Panel links) Binder handles and which it passes back to Explorer.

## Phases

1. **Browse:** window, sidebar, toolbar, list view with expand-in-place, path
   bar, status line, navigation history, open files, live updates, icons/kinds.
2. **Operate:** copy/cut/paste, rename, delete/recycle, undo, new folder/file,
   drag and drop, own progress + conflict UI, context menu + "More options".
3. **Find & places:** search, Recents, favorites editing, Network, Recycle Bin
   view (restore/empty), ZIP folders, properties.
4. **Views & polish:** Icons, Columns, Gallery views, quick preview (Space),
   tags, share, tabs, settings dialog, default-file-manager switch.
5. **Ship:** Forge installer, README/banner, release flow.

Each phase ends with the user testing it before the next starts.

## Calls I made (not discussed — check these)

- Red/yellow/green window buttons kept (part of the look) with Windows snap
  behaviour preserved.
- Mac sidebar items mapped to Windows equivalents as listed; AirDrop dropped.
- Windows keyboard shortcuts rather than Mac ones.
- Magenta selection by default, user-configurable.
- Default-file-manager registration is opt-in and late (phase 4).
- Tags: stored by Binder (NTFS alternate data stream on the file so they travel
  with it on NTFS volumes), phase 4.
- Tabs: phase 4, not v1 of the look.
- Recents = Windows' own recent items; Shared = this PC's network shares.
- The implementation plan covers phase 1 in detail and outlines later phases;
  each later phase gets its own detailed plan after the previous one is tested.

## Left to the builder

- Exact COM interop approach (CsWin32 source generator vs hand-written
  `ComImport`), code layout into partial classes like Texticle, caching
  strategy, icon assets for the app itself, test approach for shell code.
