<p align="center"><img src="docs/images/icon.png" width="96" height="96" alt="Binder icon"></p>

<h1 align="center">Binder</h1>

<p align="center"><b>A calm, Finder-style file manager for Windows 11.</b><br>
Native, fast, and built to replace File Explorer.</p>

<p align="center">
  <a href="https://github.com/fezcode/Binder/releases/latest"><img alt="Latest release" src="https://img.shields.io/github/v/release/fezcode/Binder?label=release&color=B8327A"></a>
  <img alt="Windows 11" src="https://img.shields.io/badge/Windows-11-0A84FF">
  <img alt=".NET 10" src="https://img.shields.io/badge/.NET-10-512BD4">
  <img alt="WinUI 3" src="https://img.shields.io/badge/WinUI-3-30D158">
  <a href="LICENSE.txt"><img alt="MIT License" src="https://img.shields.io/badge/license-MIT-8E8E93"></a>
</p>

<p align="center">
  <a href="#install">Install</a> &nbsp;·&nbsp;
  <a href="#features">Features</a> &nbsp;·&nbsp;
  <a href="#keyboard-shortcuts">Shortcuts</a> &nbsp;·&nbsp;
  <a href="#how-binder-treats-your-files">Safety</a> &nbsp;·&nbsp;
  <a href="#build-from-source">Build</a>
</p>

<p align="center"><img src="docs/images/list.png" alt="Binder in List view with a Markdown file selected and the preview pane open"></p>

Binder brings the quiet, rounded look of the Mac Finder to Windows without pretending Windows is a Mac.
Folders open in place, every view shares the same selection and shortcuts, and all copying, moving and
deleting is done by Windows itself, exactly as Explorer does it. It is a native WinUI 3 app: no web view,
no Electron, no runtime to install.

## Highlights

- **Four views.** List with folders that expand in place, Icons with real thumbnails, Columns, and
  Gallery. Each folder remembers its own view, sort and grouping.
- **Quick Look.** Press Space to preview pictures and text without opening them, and arrow through the folder.
- **Colour tags.** Finder-style tags stored with the file on NTFS, with a sidebar place for each colour.
- **Tabs, search and places.** Tabs with their own history, live search with filters such as `kind:pdf`
  or `size:>10MB`, Recents, Network, the Recycle Bin and ZIP files you can browse like folders.
- **Undo everything.** Copies, moves, renames, new folders and deletes all undo, and undo never
  overwrites anything.
- **Replace File Explorer.** One switch makes folders, drives and Win+E open in Binder. Turning it off,
  or uninstalling, puts Explorer back exactly as it was.
- **Looks at home.** Dark, light or automatic themes, an accent colour, acrylic transparency you can tune,
  and Mac-style or Windows-style window buttons.

## Screenshots

<table>
  <tr>
    <td width="50%"><img src="docs/images/icons.png" alt="Icons view with picture thumbnails"><p align="center"><sub>Icons, with real thumbnails</sub></p></td>
    <td width="50%"><img src="docs/images/columns.png" alt="Columns view showing a project folder"><p align="center"><sub>Columns</sub></p></td>
  </tr>
  <tr>
    <td><img src="docs/images/gallery.png" alt="Gallery view with a large picture and a filmstrip"><p align="center"><sub>Gallery</sub></p></td>
    <td><img src="docs/images/quicklook.png" alt="Quick Look previewing a picture"><p align="center"><sub>Quick Look (Space)</sub></p></td>
  </tr>
  <tr>
    <td><img src="docs/images/settings.png" alt="Settings laid out like System Preferences"><p align="center"><sub>Settings, laid out like System Preferences</sub></p></td>
    <td><img src="docs/images/light.png" alt="Binder in the light theme"><p align="center"><sub>Light theme</sub></p></td>
  </tr>
</table>

## Install

1. Download **Binder-Setup-x.y.z.exe** from the [latest release](https://github.com/fezcode/Binder/releases/latest).
2. Run it. Binder installs for your user only (no administrator rights) into
   `%LOCALAPPDATA%\Programs\Binder`, with optional Start menu and desktop shortcuts.
3. To use Binder instead of File Explorer, open **Settings** (Ctrl+,) and choose **Replace Explorer**.

Requirements: Windows 11, x64. The installer is self-contained: .NET and the Windows App SDK are included.
Uninstall from Settings > Apps like any other app; uninstalling always restores File Explorer. Your
preferences live in `%APPDATA%\fezcode\Binder` and are kept unless you ask the uninstaller to remove them.

## Features

### Browse in place

Click the arrow beside a folder, or select it and press Right, and its contents appear indented underneath;
Left folds it away. Hold Alt while clicking the arrow to open three levels at once. Double-click a folder,
or press Enter, to step into it.

Click a column heading to sort, and again to reverse. Drag the lines between headings to resize, and
right-click them to choose from fifteen columns: Date Modified, Created and Accessed, Size, Kind,
Extension, Tags, Dimensions, Length, Authors, Comments, Owner, Attributes and Where. Group by kind, date or
size, keep folders on top, or calculate every folder's size.

The path bar at the bottom shows where you are. Click any part to jump there, click the arrow after a part
to pick a folder inside it, or right-click a part for Open in New Tab, Copy Path, Open in Terminal, Pin to
Sidebar and the full Windows menu.

### Select the way you expect

Drag a selection box from empty space in List or Icons view; hold Ctrl to add to the selection. The
button at the bottom right lets the box start on top of items too. Type the start of a name to jump to it.

### Work with files

Copy, cut and paste work with Explorer in both directions. Rename with F2, or select several items and
press F2 to rename them all at once (replace text, add text, or number them, previewed first). Ctrl+Alt+N
puts the selection in a new folder. Duplicate with Ctrl+D.

When a name is already taken, Binder asks: Replace, Keep Both or Skip (folders can Merge), with "Apply to
all". Long operations show progress with Cancel. Delete moves items to the Recycle Bin; Shift+Delete deletes
permanently after asking.

The right-click menu adds Compress (ZIP, 7z, tar.gz), Extract All (ZIP, 7z, RAR, tar), Quick Actions for
pictures (rotate losslessly, make a PDF), Get Info (details, comments, Locked and Hidden), Share and
Properties. **More options** opens the full Windows menu with every shell extension you have installed.
Drag items onto folders, sidebar places or parts of the path, or out to other apps.

### Places, search and tags

The sidebar holds Pinned folders, Favorites, Locations (drives appear and disappear as you plug them in,
and removable drives can be ejected), saved searches and Tags. Recents, Shared, This PC, Network and the
Recycle Bin (with Put Back) are places too, and ZIP files open like folders.

Ctrl+F searches everything below the current folder as you type. Add filters such as `kind:image`,
`size:>10MB`, `date:thisweek` or `content:` words; indexed folders answer from Windows Search. Save a search
to keep it in the sidebar.

### Views and preview

Switch views with Ctrl+1 to Ctrl+4. Icons and Gallery show real thumbnails; Columns shows the folders
above you side by side. The preview pane (Ctrl+Shift+P) shows pictures, PDF pages, audio and video, text,
and details. Space opens Quick Look; the arrow keys move through the folder while it is open.

### Settings

Settings (Ctrl+, or the **...** menu) is laid out like the classic macOS System Preferences: search,
back and forward, and a pane for each area.

| Pane | What it holds |
| --- | --- |
| General | Default view, preview pane, box select on items |
| Appearance | Dark, light or automatic theme, accent colour, transparency, window buttons |
| Sidebar | Which pins, favorites, places, drives and tags the sidebar shows |
| Views | List columns, icon size, folder sizes |
| Files & Folders | Filename extensions, hidden files |
| Network | Network in the sidebar, Map and Disconnect Network Drive |
| Terminal | Windows Terminal, PowerShell 7, Windows PowerShell, Command Prompt or a custom command; the `binder` command on PATH (`binder .` opens the current folder) |
| Menubar | Binder's menus in the Hisashi menubar, when it's running |
| Keyboard | Every shortcut |
| Replace Explorer | Open folders, drives and Win+E with Binder, and put Explorer back |
| About | Version, build and the technology Binder is made with |

## Keyboard shortcuts

| Action | Shortcut |
| --- | --- |
| Open the selected item | Enter |
| Expand / collapse a folder | Right / Left |
| Back / forward | Alt+Left / Alt+Right, Backspace, mouse side buttons |
| Enclosing folder | Alt+Up |
| Go to a folder by path | Ctrl+L |
| Search | Ctrl+F |
| Quick Look | Space |
| List / Icons / Columns / Gallery | Ctrl+1 / 2 / 3 / 4 |
| New tab / close tab / next tab | Ctrl+T / Ctrl+W / Ctrl+Tab |
| Copy / cut / paste | Ctrl+C / Ctrl+X / Ctrl+V |
| Duplicate | Ctrl+D |
| Rename (several selected: rename them all) | F2 |
| New folder / new folder with selection | Ctrl+Shift+N / Ctrl+Alt+N |
| Get Info | Ctrl+I |
| Move to Recycle Bin / delete permanently | Delete / Shift+Delete |
| Undo / redo | Ctrl+Z / Ctrl+Y |
| Select all / invert selection | Ctrl+A / Ctrl+Shift+I |
| Preview pane | Ctrl+Shift+P |
| Show hidden files | Ctrl+Shift+. |
| Refresh | F5 |
| Settings | Ctrl+, |

## How Binder treats your files

- **Windows does the work.** Every copy, move, rename and delete goes through the Windows Shell's
  `IFileOperation`, the same engine Explorer uses. Binder never moves bytes itself.
- **Nothing is overwritten silently.** Only items you chose to Replace are replaced. Undo never overwrites
  something that has since taken an item's old place.
- **Renaming many items is crash-safe.** Batch renames go through temporary names with a journal, so
  swaps and chains can't collide, and anything a crash interrupts is put back on the next start.
- **Rotating JPEGs is lossless.** Binder changes the EXIF orientation instead of re-encoding the image.
- **Folders stay renameable.** Binder watches drives without holding handles inside your folders, so other
  programs can still rename or move them, and USB sticks still eject.
- **Open in Terminal can't be hijacked by a folder name.** Terminal commands are built argument by
  argument, programs are found by full path, and folder names never reach shell code.
- **Replacing Explorer is reversible.** Only your own user's settings change, and Binder records exactly
  what it replaced.

## Built with

| | |
| --- | --- |
| Language | C# on .NET 10, published self-contained for win-x64 |
| UI | WinUI 3 on the Windows App SDK 1.8, unpackaged |
| Shell | `IFileOperation`, `IShellItemImageFactory`, `IContextMenu`, Windows Search |
| Archives | System.IO.Compression (ZIP, tar.gz) and Windows' bsdtar (7z, RAR) |
| Typeface | Inter |
| Installer | Forge |

## Build from source

You need Windows 11 and the .NET 10 SDK.

```powershell
dotnet run --project src/Binder              # run
dotnet run --project src/Binder -- C:\Users  # run, opening a folder
dotnet test tests/Binder.Core.Tests          # unit tests
.\build.ps1                                  # self-contained publish into dist\win-x64
.\installer.ps1                              # dist\installer\Binder-Setup-<version>.exe (needs ..\Forge)
.\version.ps1                                # report or bump the version
.\tools\make-icon.ps1                        # redraw the app icon
```

| Folder | What's in it |
| --- | --- |
| `src/Binder.Core` | Model, folder reading, shell lookups, file operations, settings. No UI; unit tested. |
| `src/Binder` | The WinUI 3 app, a thin view over Core |
| `tests/Binder.Core.Tests` | xUnit tests |
| `docs` | Design notes and images |

## License

MIT. See [LICENSE.txt](LICENSE.txt). Inter is licensed under the SIL Open Font License.
