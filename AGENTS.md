# Binder working and release flows

Binder is a WinUI 3 file manager (C# / .NET 10 / Windows App SDK 1.8) meant to
replace File Explorer, with a Finder-style look. Windows 11 only. It is published
unpackaged and self-contained for `win-x64`, and installed with Forge (the sibling
`../Forge` project). It is listed in Airlift
(`properties.piml` holds `(airlift) true`).

Design: `docs/superpowers/specs/2026-12-02-binder-design.md`.

## Layout

- `src/Binder.Core` — model, formatting, folder reading, shell lookups, settings.
  No WinUI; everything here is unit tested.
- `src/Binder` — the WinUI 3 app, a thin view over Core.
- `tests/Binder.Core.Tests` — xUnit tests (`dotnet test tests/Binder.Core.Tests`).

## Folder watching never holds handles inside watched folders

NTFS refuses to rename or move a folder while any handle is open beneath it, so a
`FileSystemWatcher` per shown folder would stop other programs renaming its parents.
`FolderWatcher` uses one recursive watcher per *fixed drive root* (filtered to the
watched folders) and polls removable/network drives (so USB sticks still eject).
Keep it that way.

## Locations

Locations are strings (`Binder.Core.Places.Location`): real folder paths, paths through a `.zip`
(read-only ZIP browsing), and virtual places `binder:thispc|recycle|network|recents|shared` and
`binder:search?in=…&q=…`. `LocationReader` reads any of them into the usual `ReadResult`. Only real
folders are writable (paste, drop, new item). Recycle Bin rows use the `$R` data path as their path.

A file's path (typed in the address bar, given at start, or "Show in Folder") opens the folder holding it with the
file selected: `Locations.TryLocate`, then `NavigateTo(folder, select: file)`. A `.zip` opens like a folder.
A window with no folder of its own (a new window, the tray, Win+E) opens `BinderSettings.StartFolder`: the last folder
when "Reopen the last folder" is on, else `HomeFolder` (Settings > General > New windows open in; may be `binder:thispc`),
else the user's home, whichever first still exists.

This PC is a page, not a list (`MainWindow.Drives.cs`, `DriveUsage` in Core): a card per drive with a `RingGauge`
coloured by `DriveMood`, a bar of all drives, "what the free space holds" lines and a Recycle Bin card
(`RecycleBin.Usage`). Drives Explorer can eject (`DriveEject.CanEject`: removable and CD drives, plus "fixed" disks on USB/FireWire/SD/MMC and mounted VHDs or disc images, from `IOCTL_STORAGE_QUERY_PROPERTY`'s bus type) get an Eject button and menu item on their card and in the sidebar; internal and network drives never do. To try it without hardware, mount a small ISO (`Mount-DiskImage`, IMAPI2FS can make one) and `Dismount-DiskImage` afterwards. `ShowDrivesPage` hides the list and its header while it shows; the rows are still loaded
behind it. To look at it without input: start a `BINDER_INSTANCE` test Binder with the argument `binder:thispc`.

## Safety rules for file operations

- Binder never implements its own copy/move/delete byte-shuffling. Everything goes
  through `IFileOperation` (`Binder.Core.Operations.ShellFileOperation`). Compress to
  ZIP only *writes a new archive*.
- Nothing is overwritten silently: only items the user resolved as **Replace** in
  `ConflictPlanner` run with `FOF_NOCONFIRMATION`. Ordinary copies/moves keep the stock
  Windows prompt for clashes that appear mid-operation.
- Undo never overwrites (`UndoHistory` leaves an item in place and reports it). Several steps that
  undo as one (Rename N Items, New Folder with Selection) are an `UndoEntry.Steps`: undone last step
  first, stopping at the first step that couldn't be fully undone, and a new folder is never binned
  while something is still inside it.
- Rename N Items renames in two passes through temporary names (`BatchRename.RenamePairsAsync`), so
  swaps and chains can't collide; paths below a renamed folder are rewritten as it goes, so a folder
  and items inside it can be renamed together. An item whose second step fails goes back to its old
  name. Each batch writes a journal first (`RenameJournal`, beside the settings) and deletes it after;
  the primary instance puts back anything a crash left at a temporary name on start-up.
- Rotate turns JPEGs by their EXIF orientation only (`JpegOrientation`: the image data is never
  re-encoded); mirrored orientations and other formats are re-encoded. Windows' WIC transcode with a
  rotation was tried and is not lossless.
- Archives other than ZIP/tar.gz go through `%SystemRoot%\System32\tar.exe` (bsdtar; the `tar` on PATH
  may be GNU tar). It can't handle names outside the ANSI code page, so ZIP and tar.gz use .NET.
  Extracting always makes a new folder ("name 2"…), never merges.
- Recycle Bin restore reads Windows' own `$I` records and moves the `$R` item back via
  `IFileOperation`. Tests that recycle must `RecycleBin.PurgeAsync` in `finally`.
- Disk-heavy and clipboard tests share the non-parallel `DiskHeavy` collection.
- Dragging items stays WinUI's own drag (`DragItemsStarting` with `InternalFormat` + StorageItems). Starting the shell's
  drag instead (`SHDoDragDrop` from `DragItemsStarting`, tried in 0.1.20) broke every drag: WinUI keeps the mouse, so
  the drag loop never saw the pointer move over a target or the button go up. Check drag changes with real mouse
  input (`mouse_event` absolute moves; `SetCursorPos` delivers almost no pointer moves and no drag ever starts).
  Known gap: a *move* to the desktop is accepted and then not done (WinUI offers StorageItems).
- Quick Actions > Set as Desktop Wallpaper (`Wallpaper`, one picture): writes the user's `JPEGImportQuality` = 100
  (HKCU\Control Panel\Desktop) so Windows doesn't re-save a JPEG at 85 %, then `SPI_SETDESKWALLPAPER`; the fit stays
  the user's. Tests never set the real wallpaper or that key.

## Servers (SFTP)

Spec `docs/superpowers/specs/2026-12-18-binder-servers-design.md`. A server place is `sftp://user@host:port/path`
(`RemoteLocation`, `LocationKind.Remote`; `LocationKind.Server` stays SMB `\\host`).

- **The switch.** `BinderSettings.ServersEnabled`, off by default. All SSH code is in `src/Binder.Remote` (the only
  project referencing SSH.NET); the app reaches it only through `RemoteGate`, whose members touching Binder.Remote types
  are `NoInlining` and whose sessions are stored as `object`, so with Servers off neither `Binder.Remote.dll` nor
  `Renci.SshNet.dll` is loaded (check: the process's module list). Keep it that way: never put a Binder.Remote type in a
  field, signature or lambda outside `RemoteGate`.
- **SSH.NET >= 2026.0.1, SFTP only.** `RemoteGuardTests` fail on an older version, on any `ScpClient`/`SshClient`/
  `RunCommand`/shell use in `src`, or on SSH.NET referenced elsewhere.
- **Links.** SSH.NET runs `realpath` before delete/rename/set-time (`GetCanonicalPath`), and servers resolve links there,
  so acting on a link acts on its target. Binder never deletes, renames, replaces or moves a link on a server
  (`SpotInfo.IsLink`, `RemoteActions`), and `SftpRemoteFs` refuses any such path that doesn't resolve to itself.
- **Identity.** `KnownHosts` reads and appends the user's real `~/.ssh/known_hosts` (`BINDER_TEST_KNOWN_HOSTS` for test
  runs). Unknown host: ask (`RemotePrompts`, or inline in the server editor: a second modal would wait for the first);
  changed or revoked: refuse, no override.
- **Secrets are never kept**: passwords, passphrases and keyboard-interactive answers are asked at every sign-in.
  `RemoteSessions` shares one connection per server (browsing and operations), held while a window shows it or an
  operation runs, closed after 10 minutes idle; a dropped connection reconnects once.
- **Names.** Every remote path is parent + validated name (`RemoteNames`); a local write target must resolve directly
  inside the destination (`RemoteNames.LocalTarget`); Windows-invalid names are skipped and reported.
- **Transfers** (`RemoteTransfer`, Core, tested against `FakeRemoteFs`) are the documented exception to "everything
  through IFileOperation": streams to `name.binderpart`, renamed into place; clashes asked up front like
  `ConflictPlanner`; a move from this PC recycles the local originals through `ShellFileOperation`; downloads get
  Mark-of-the-Web. Server deletes are permanent (danger modal). No Undo for server actions. Opening a server file
  downloads a read-only copy to `%TEMP%\Binder\Remote`.
- Icons for `sftp://` rows come from the extension (`IconProvider.ShellPath`): the shell never parses a server address.
- **~/.ssh/config and ssh-agent.** `SshConfig` reads Host blocks (HostName, User, Port, IdentityFile; `Match`/`Include`
  not followed); aliases join the sidebar's Servers and `sftp://alias/` connects where the config says (known_hosts is
  checked for the real host). `SshAgent` speaks the agent protocol to `\\.\pipe\openssh-ssh-agent` (SSH.NET has none):
  agent keys are tried first and sign inside the agent through a custom `DigitalSignature`. Tests use a fake agent pipe.
- **Uploads** use SSH.NET's pipelined `UploadFileAsync` with `canOverride: false` (exclusive create): 200 MB over loopback
  took ~1 s, against 4.7 s writing a stream and 2.6 s for `scp.exe` (measured 2026-12-18). Downloads stream (~1 s).
- **Search** on a server walks it over SFTP (`RemoteSearch`: names, kind/date/size filters, no contents; 5000 folders).
  **Quick Look** fetches a file up to 50 MB when asked (`RemoteGate.FetchCopyAsync`). **Thumbnails** of server pictures are
  opt-in (`ServerThumbnails`, off: drawing one downloads it, up to 10 MB, cached by path, date and size).
- **Opening** a server file gives an editable copy (`RemoteEdit`, watched by `MainWindow.RemoteEdits`): each save is
  uploaded; a server copy that changed since is never overwritten without asking (replace, save as a copy, don't save).
- **Dragging out**: server files are offered to other apps as streamed `StorageFile`s (downloaded when dropped; copy only,
  folders not offered). Drags of server items offer Copy only; moves inside Binder still happen (Binder does them).
- Tests: `SftpIntegrationTests` run only with `BINDER_TEST_SFTP=1` and Docker (an `atmoz/sftp` container on
  127.0.0.1:2222 that the fixture starts and removes). Without input: `BINDER_TEST_DIALOG=servers|servereditor|remotecopy|serversoff|remoteedit`
  (`remotecopy` copies `BINDER_TEST_FILE` to the server folder `BINDER_TEST_DEST`).

## Operations never fail or wait in silence

`OperationsController` runs one operation at a time (a second one says it is waiting). What an operation couldn't do
is shown in a modal after it ends (`Report` / `Fail` -> `Dialogs.ShowProblemAsync`, text from `ProblemReport` in Core),
never only in a banner; a file in use names the program holding it (`LockingPrograms`, Restart Manager) and delete
and rename offer Try Again. Shell operations are watched (`RunAsync(watch: true)`): every sink callback is a sign of
life, a Windows prompt left behind the window (`ShellPrompts.Find`) is brought forward, and after 10 s of silence
`Dialogs.StallWarning` asks whether to keep waiting (Esc keeps waiting; it closes itself when progress resumes).
Archive and PDF work reports nothing, so it is not watched. A row in the list says what runs ("Moving 3 items…", with its bar) and, once done, what was done ("Moved 3 items": `OperationText`). Clicking a row opens its details (`OperationDetails`, a non-blocking `Modal` with `Blocking = false`): % done,
a speed graph whose x is "% complete" (`SpeedGraph`, also small in the running row), speed, time elapsed/left, items
and size left. The numbers are `OperationStats` (Core): Windows reports only a fraction, so bytes come from that and the
size measured beside the operation (`OperationStats.Measure`). `BINDER_TEST_DIALOG=opdetails` copies `BINDER_TEST_FILE`
into `BINDER_TEST_DEST` with the details open. An operation still running after 0.5 s shows a start toast ("Copying “x”…", from/to), and one
that finished after a second or more shows a done toast in the window's bottom-right corner for 5 s
(`ShowDoneToast`: a bar fills along its bottom, the pointer over it holds it, a click opens the details). Rows in the
list update in place (`OpRow`); rebuilding them on every report made clicks miss and the hover flash. The toolbar button is a checklist when idle, arrows in the
ring while running and a red warning until a failure has been looked at. Without input:
`BINDER_TEST_DIALOG=problems|stall|stallrun|oplist|inuse` (`inuse` deletes `BINDER_TEST_FILE` while holding it open).

## Commit messages

Use a normal commit title and body. For multiline messages write a temporary
UTF-8 file and use `git commit -F <file>`; PowerShell 5.1 can split inline quoted
messages.

## Version source of truth

`src/Binder/Binder.csproj` `<Version>` is the single source of truth.
`version.ps1` reports, bumps and keeps `forge.toml` in step:

```powershell
.\version.ps1                  # report every location + consistency
.\version.ps1 -RequireBuild    # also check the published dist/win-x64 binary
.\version.ps1 -Bump patch
.\version.ps1 -Set 0.2.0
```

## Window buttons and snap layouts

The red/yellow/green circles are plain XAML elements inside a `Passthrough` non-client
region; the rest of the toolbar strip is the `Caption` (drag) region. WinUI's
`NonClientRegionKind.Maximize` was tried for native snap layouts but proved unreliable:
Windows swallowed the press, and after the window moved the region stopped receiving
input. A Win32 `WM_NCHITTEST`/`HTTRANSPARENT` subclass of the XAML child windows did not
receive hit tests either. So: clicking green toggles maximize in XAML, and resting the
pointer on it for 600 ms sends Win+Z (only when Binder is the foreground window), which
opens the same Windows 11 snap layouts flyout (`Binder.Core.Shell.SnapLayouts`; its
`INPUT` struct must stay 40 bytes on x64 or `SendInput` silently fails — there is a test).

## Single instance and background mode

Every launch first offers its folder to a running Binder over the per-user pipe
(`Program.PipeName`, `Binder.Core.Polish.InstancePipe`); if one answers, the new process exits. `Program.Main`
(the XAML-generated Main is disabled) does this *before WinUI starts* when the instance mutex exists, so a
hand-off costs a fraction of a second. A request is sent once (`InstancePipe.Send` tells `NoInstance`, which may
retry, from `Unconfirmed`, which must not), and the caller waits up to 20 s for a cold instance's window: the
old 1.5 s limit plus a resend opened the folder two or three times. In background mode the app builds one hidden
spare `MainWindow` 4 s after start (`App.ScheduleSpareWindow`) and uses it for the first window
(`PrepareToShow`): cold first window ~0.15 s instead of seconds, for ~145 MB while idle.
`BINDER_TEST_SPARE=1|0` lets a `BINDER_INSTANCE` test run `--background` windowless with/without the spare
(no tray icon, no hook).
`--background` runs with no window, a tray icon and a Win+E low-level keyboard hook
(`Background/`; the hook swallows E and taps VK 0xE8 so Start doesn't open). The app uses
`DispatcherShutdownMode.OnExplicitShutdown` and quits on the last window only when not in
background mode. "Open folders with Binder" (`DefaultFileManager`) writes only HKCU and
records what it replaced; `Binder.exe --restore-explorer` undoes it. While it is on, *any* primary Binder
turns on the tray icon and Win+E hook (an installer or Quit ends the sign-in one; a Binder opened by hand
afterwards must take over), never a `BINDER_INSTANCE` test instance; the installer restarts `--background`
after an upgrade, which exits at once when the mode is off. Tests use
`HKCU\Software\BinderTests\…` and never enable the real mode.

The running instance confirms each hand-off once its UI thread acted on it; a per-session mutex picks
the primary. For automated runs next to the user's own Binder, set `BINDER_INSTANCE=.test` (separate
pipe and mutex) and `BINDER_SETTINGS=<scratch>\settings.json` (separate settings and tags.json, so a
test never changes the user's preferences); `BINDER_TEST_INJECTED_WINE=1` lets a synthetic Win+E reach
the hook.

Tags live in the `:Binder.Tags` NTFS stream (`Tags`), restoring LastWriteTime and read-only. The stream
is the truth; `TagIndex` (tags.json beside the settings) only remembers where tagged items are, for the
sidebar's `binder:tag?c=<colour>` places, and prunes items that are gone or untagged.

## Views

Each folder remembers its own view, sort and grouping (`BinderSettings.FolderViews`, least recently
used dropped past 500); `View`/`Sort`/`GroupBy` are the defaults for the rest. The window keeps the
effective values in `currentView`/`currentSort`/`currentGroup`: read those, not the settings. Group
headers are `RowNote.Group` rows, so like every note row they are never acted on as files (check
`IsNote`). Search results never remember a view (every query is a new location).

## Themes

Binder's own brushes (`Theme/BinderTheme.xaml`) are shared app-wide and recoloured in place from
`ThemePalette` (Core) when the theme changes, so every key there needs a dark and a light colour (a
test checks the keys match). Don't hard-code panel colours in XAML or code: add a brush key. The acrylic
backdrop is updated in place (`BinderBackdrop.Update`); replacing `SystemBackdrop` repeatedly crashed.
Selection colours, in every view: text on the accent uses `SelectedText` (dark on a light accent), and only text
that sits *on* the accent may use it. Details rows and the current Columns column put the name on the accent pill;
an Icons tile has a grey `TileSelected` box behind the icon and the accent pill only behind its name (`NameBackground`
/ `NameBrush`), and the Gallery strip outlines its box with the accent; ancestor columns mark their open folder in grey.
The stock item brushes (selected/pressed/pointer-over foregrounds, GridView's inner selection border) are all
overridden: left alone they drew white text on a light accent or grey boxes round every tile. Every key also needs a `ThemePalette.HighContrastRoles` entry: under a Windows high-contrast theme the
brushes take system contrast colours. Don't subscribe to `AccessibilitySettings.HighContrastChanged`
(unpackaged apps crash at start); `UISettings.ColorValuesChanged` fires for it.

## The binder command

`bin\` beside Binder.exe holds only `binder.cmd` (cmd, PowerShell) and `binder` (Git Bash), which start
Binder.exe with their arguments and return at once. `CommandLinePath` adds or removes that folder in the
user's own PATH (HKCU\Environment, keeping the value's REG_EXPAND_SZ kind) and broadcasts WM_SETTINGCHANGE.
Settings > Terminal has the switch; `--add-to-path` runs after a fresh install only (upgrades keep the user's
choice) and `--remove-from-path` before uninstall. Never put the install folder itself on PATH: its runtime
DLLs would be found by other programs. Tests use `HKCU\Software\BinderTests\…`, never the real PATH.

## Open in Terminal

`Terminal.TryCommand` builds every terminal start: no shell execute, the folder as working directory and
as `BINDER_PATH`, programs by full path (built-ins from their system folders, custom ones from PATH,
never the current folder). A custom command is split into arguments first and `{path}` is filled in
inside each, so a folder name can't add or break arguments; `{path}` is refused as the program and inside
shell code (cmd /c /k /r, PowerShell -Command/-EncodedCommand, sh -c, wsl except --cd). Keep it that
way: never build a terminal command line by text substitution.

## Hisashi menubar (hoswl)

Binder is a client of Hisashi's OS Window Layer (`../hisashi/docs/hoswl-protocol.md`): NDJSON over
`\\.\pipe\hoswl`. `HoswlProtocol` builds the lines (and rejects what Hisashi would drop a client for:
duplicate ids, over 512 items or 8 levels); `HoswlClient` connects in the background, retries every 2 s,
re-sends hello + menus after a reconnect, and never blocks or throws. The app has one client (Hisashi
matches windows by pid; Binder is one process); `MainWindow.BuildMenubar` describes the active window's
state and `RunMenubarCommand` runs clicks. Call `MenubarChanged()` where menu state changes. Tests use a
private pipe name with a stand-in server; never the real `hoswl`. The client connects with `CurrentUserOnly`
and identification-only impersonation, runs a click only for an enabled item it sent last (never while the
menubar is off), drops lines over 64 KB, and queues writes for a writer task: never write to the pipe while
holding a lock the reading loop or the UI thread needs.

## Modals

Every dialog is a `Modal` from `Operations/Dialogs.cs` (`Dialogs.Create`: icon badge, title, message, pill buttons;
a danger modal starts on Cancel): a window of its own, *not* owned by its Binder window (the user wants to move it
anywhere, cover it, find it in the taskbar and Alt+Tab as "title - Binder"). It opens centred over that window, which
is disabled with `EnableWindow` until the modal is answered and re-enabled *before* the modal closes. Since Windows
only brings an *owned* modal forward, `ForwardClicks` subclasses the locked window: a click on it (`WM_SETCURSOR` with
`HTERROR`) or activating it (`LockedWindowInput`, Core) calls `Modal.Nudge`, which brings the modal forward, beeps
(`MessageBeep`) and blinks it (frame flash plus a content blink: the frame flash is faint with no title bar). It drags by
its top strip and title (non-client `Caption` rects) and carries the user's window buttons in close-only form
(`WindowButtons.CloseOnly` / `CaptionButtons.CloseOnly`). Its size follows its content by measuring the real frame
(`Modal.Fit`): `ResizeClient` is wrong for a collapsed title bar. Pill buttons set their own PointerOver/Pressed
brushes; the stock hover hid the label. `Dialogs.IsOpen` also stops the window's key handler, Quick Look and
menubar commands. Never use `ContentDialog`. A second modal on one window waits for the first. For a look without
sending keys, a `BINDER_INSTANCE` test run takes `BINDER_TEST_DIALOG=delete|clash|pattern|about|rename` (`rename`: F2 on the first file, in `BINDER_TEST_VIEW`) (and the operation ones above).

Sizes (`SizeFormatter`) are decimal like Finder unless Settings > General > Sizes is Binary (`BinderSettings.BinarySizes`,
`SizeFormatter.Binary`): 1 KB = 1024 bytes, labelled KB/GB as Explorer does, free space cut (not rounded) to two decimals,
so This PC matches Explorer. Tests pass `binary:` explicitly and never set the static.

Settings is a window of its own too (`MainWindow.Settings.cs`, `prefsWindow`; one per Binder window, closed with it), not owned
and not locking anything. It keeps the sheet's look: the same card, header and Mac-style buttons, the frame's border coloured
`PopupBorder` (`DWMWA_BORDER_COLOR`), the window's theme (`ApplyPrefsTheme`), and a height that follows the page (360-700,
`FitPrefs`). Its header is the drag region; modals opened from it use `PrefsRoot` and sit over it (`App.OwnerFor`).

Typing letters (`TypeAhead`, Settings > General): a repeated letter with no such name cycles to the next match;
`TypeAheadMode.FirstLetter` makes every key a first-letter jump.

## Accessibility

List rows announce `RowVm.ToString()` ("name, kind"). Icon-only buttons get their automation name from
visible text or the tooltip (`NameIconButtons`); give buttons built in code an explicit
`AutomationProperties.Name`. A UI Automation sweep should find no unnamed buttons.

## App icon

`tools/make-icon.ps1` draws the icon as vectors at every size and writes `src/Binder/Assets/Binder.ico`
and `docs/images/icon.png`; `-Preview sheet.png` renders the variants side by side. Edit the script
rather than the .ico.

## Self-contained WinUI 3

`WindowsAppSDKSelfContained=true` plus `--self-contained` ship both runtimes in
the publish folder. `WindowsPackageType=None` keeps it unpackaged. Not a
single-file build: keep the whole folder (`*.pri`, `*.xbf`, runtime DLLs)
together. `.\build.ps1` publishes `dist/win-x64` and fails if `Binder.pri`, the
compiled XAML or `Assets\Binder.ico` is missing.

## RELEASE workflow

Only an explicit request to **RELEASE** triggers this; it mirrors Texticle's flow
(`../texticle/AGENTS.md`). Ordinary fixes and builds do not imply a version bump,
commit, push, tag, or GitHub release.

1. `.\version.ps1 -Bump patch` (or `-Set x.y.z`).
2. `.\installer.ps1` publishes `dist/win-x64`, checks the published binary's version
   (`version.ps1 -RequireBuild`), validates `forge.toml` and writes
   `dist/installer/Binder-Setup-<version>.exe`. Needs `../Forge/build/forge.exe`.
3. Commit, tag `vX.Y.Z`, push, and
   `gh release create vX.Y.Z dist/installer/Binder-Setup-X.Y.Z.exe --title "Binder vX.Y.Z" --notes-file <file>`.

The uninstaller's `before_uninstall` hook runs `Binder.exe --restore-explorer`, which
quits a running Binder over the pipe and undoes "Open folders with Binder".

## Urban Tasks agent key

The Urban Tasks agent key lives in `D:\Workhammer\.secrets\urban-tasks-agent.key`, shared by every Workhammer project
(there is no `.secrets` folder in this repo any more). Read it from there; never print or commit it.

## Build maintenance

- Never clean all of `dist`; `build.ps1` only replaces `dist/<rid>`.
- Preferences (settings.json, tags.json, rename journals, crash.log) live in `%APPDATA%\fezcode\Binder`, like every
  fezcode app (`BinderSettings.AppFolder`).
- Binder keeps no activity log. `LastFolder` is written only while "Reopen the last folder" is on (`NoteFolder`;
  turning it off erases it). `crash.log` holds unexpected errors only and is capped (`CrashLog`: at 256 KB it becomes
  `crash.old.log`, so at most two are kept).
- Keep the Forge ID `com.fezcode.binder` stable.
