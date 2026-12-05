<p align="center"><img src="docs/images/icon.png" width="76" height="76" alt=""></p>

<h1 align="center">Binder</h1>

<p align="center">A native Windows file manager with a calm, Finder-style window.</p>

<p align="center">
  <a href="#keyboard-shortcuts">Keyboard shortcuts</a>
  &nbsp; · &nbsp; <a href="#build">Build from source</a>
  &nbsp; · &nbsp; <a href="#roadmap">Roadmap</a>
</p>

![Binder showing a Documents folder with two folders expanded in place and a file selected](docs/images/banner.png)

## Browse in place

Folders open in place: click the arrow beside a folder, or select it and press **→**, and its contents
appear indented underneath. **←** folds it away again. Hold **Alt** while clicking the arrow to open
three levels at once. Double-click a folder (or press **Enter**) to step into it; double-click a file
to open it with its usual app.

Sort by clicking a column heading, and click it again to reverse the order. Drag the lines between
headings to resize the columns, and right-click the headings to choose which columns appear: Date
Modified, Date Created, Size, Kind, Tags, Dimensions, Length and Authors. When the columns are wider
than the window, the list scrolls sideways. The Sort menu can **Group By** kind, date or size, keep
folders on top or mixed in, and **Calculate All Sizes** so folders show their totals. Each folder
remembers its own view, sort and grouping. Long names are shortened from the middle, so the end of the name and its
extension stay visible.

The bar at the bottom shows where you are. Click any part of the path to jump there, or the arrow
after a part to pick one of the folders inside it. Right-click **Back** or **Forward** for the places
they would take you. Under it,
Binder tells you how many items are selected and how much space is left on the drive.

## Always up to date

When files change on disk, in Explorer, a download or a build, Binder updates the list within a
moment and keeps your selection and scroll position. If the folder you are looking at is deleted or
a USB stick is pulled out, Binder moves to the nearest folder that still exists.

## Get around

The sidebar holds your **Favorites** (Applications, Desktop, Documents, Downloads),
**Locations** (OneDrive, your home folder and every drive) and **Tags**. Drives appear and
disappear as you plug them in, and removable drives have an eject button. Drag the sidebar's edge to
make it wider or narrower.

Right-click a folder, or the empty space in one, and choose **Pin to Sidebar** to add it to a
**Pinned** section at the top. Right-click a pin to unpin it, or drag pins and favorites to reorder them. Right-click any built-in
entry to hide it, or choose **Edit Sidebar…** to tick entries on and off in one place.

Click the folder name at the top, or press **Ctrl+L**, and type a path. `%USERPROFILE%`-style
variables work. The **⋯** menu can copy the current path, open a terminal there, show hidden files
and move the window buttons to the right-hand side.

## Work with files

Copy, cut and paste with the usual shortcuts. They work with Explorer in both directions, so you can
copy in Binder and paste on the desktop, or the other way round. Pasting into the folder an item came from
makes a "- Copy". Rename with **F2** (or click a selected name once more), make a folder with
**Ctrl+Shift+N**, and duplicate with **Ctrl+D**. With several items selected, **F2** renames them all
at once (replace text, add text, or number them, previewed first), and **Ctrl+Alt+N** puts them in
a new folder (**New Folder with Selection**). Both undo in one step.

Deleting moves items to the Recycle Bin; **Ctrl+Z** brings them back. **Shift+Delete** deletes
permanently after asking. Undo also reverses copies, moves, renames and new items, and it never
overwrites something that has since taken an item's old place.

When a name is already taken, Binder asks: **Replace**, **Keep Both** or **Skip** (folders offer
**Merge**), with "Apply to all" for the rest. Long operations show a progress panel with Cancel.
All copying, moving and deleting is done by Windows itself, the same way Explorer does it.

Right-click an item or the empty space for Binder's menu, including Compress (ZIP, 7z or tar.gz),
Extract All (ZIP, 7z, RAR, tar), Quick Actions for pictures (rotate, make a PDF), Copy Path, **Get
Info** (**Ctrl+I**: details, a comment, Locked and Hidden) and Properties. **More options** opens the full Windows menu with all your shell extensions. Drag items
onto a folder, a sidebar location or a part of the path (hold them there and the folder opens);
drag them out to Explorer, the desktop or
another app. Within one drive a drag moves; across drives it copies; hold **Ctrl** to copy or
**Shift** to move.

## Places and search

The sidebar opens **Recents** (the files Windows lists as recently used), **Shared** (folders this
PC shares), **This PC**, **Network** (mapped drives and saved network locations; type `\\server`
with Ctrl+L to see a server's shares) and the **Recycle Bin**, where you can **Put Back** items,
delete them for good, or empty the bin. Favorites are yours to edit: right-click a folder and choose
**Add to Favorites**; right-click a favorite to remove it or move it up or down.

ZIP files open like folders: browse inside, open a file (Binder extracts a temporary copy), or choose
**Extract All** to unpack the archive into a new folder next to it.

Press **Ctrl+F** (or the magnifying glass) and type to find items whose names contain the text,
anywhere below the folder on screen. Add filters such as `kind:pdf`, `kind:image`, `size:>10MB`,
`date:thisweek`, or `content:` words to look inside files. Indexed folders answer from the Windows
Search index; others are scanned, with results appearing as they're found. **Save Searchâ€¦** keeps a
search in the sidebar.

## Views, preview and tags

Switch between **List**, **Icons**, **Columns** and **Gallery** with the view button or
**Ctrl+1** to **Ctrl+4**. Icons and Gallery show real thumbnails of photos, videos and documents;
Columns shows the folders above you side by side, each headed with its name, with a preview of the
selected file. Drag the grip between columns to make them wider. Every view supports the same
selection, shortcuts, menus and dragging.

**View â€º Show Preview** (**Ctrl+Shift+P**) adds a pane with the selected item: pictures, the first
page of PDFs, playable audio and video, the start of text files, and the details. The View menu can
also hide file extensions, and in Icons view a slider in the status bar sets the icon size.

Press **Space** to preview the selected item without opening it: pictures, the start of text files,
or a large icon with details for everything else. The arrow keys move through the folder while the
preview is open; **Space** or **Esc** closes it.

Give items colour tags (red, orange, yellow, green, blue, purple, gray) from the tag button or the
right-click menu. The dots appear after the name. Tags are stored with the file on NTFS drives and never
change its contents or its modified date. Click a colour under **Tags** in the sidebar to see every
item with that tag that Binder has tagged or shown. **Share** sends selected files through the
Windows share sheet. Badges that apps like Git put on icons appear as in Explorer, and files in OneDrive
show whether they're online only, on this device, or always kept on it.

## Tabs and settings

**Ctrl+T** opens a new tab, **Ctrl+W** closes it and **Ctrl+Tab** switches. Middle-click a folder, or
right-click it and choose **Open in New Tab**. Each tab keeps its own back and forward history.

**Settings** (in the **⋯** menu, or **Ctrl+,**) chooses the window button side, the accent colour,
**Dark**, **Light** or **System** appearance (System follows Windows), how see-through the window
and the sidebar are (or **Reduce transparency** for a solid window), hidden files and the default
view.

## Use Binder instead of File Explorer

In Settings, turn on **Open folders with Binder**. Folders and drives you open anywhere, and **Win+E**,
then open in Binder, which starts quietly at sign-in with a tray icon so new windows appear instantly.
Only your own user settings change. Turning the switch off, pressing **Restore Explorer**, or
uninstalling Binder puts File Explorer back exactly as it was.

## Keyboard shortcuts

| Action | Shortcut |
| --- | --- |
| Open the selected item | Enter |
| Expand / collapse a folder | → / ← |
| Back / forward | Alt+← / Alt+→, Backspace, mouse side buttons |
| Up to the parent folder | Alt+↑ |
| Go to a folder by path | Ctrl+L |
| Refresh | F5 |
| Show / hide hidden files | Ctrl+Shift+. |
| Select all | Ctrl+A |
| Jump to a name | Start typing it |
| Copy / cut / paste | Ctrl+C / Ctrl+X / Ctrl+V |
| Duplicate | Ctrl+D |
| Rename (several selected: rename them all) | F2 |
| New folder with the selected items | Ctrl+Alt+N |
| Get Info | Ctrl+I |
| Invert selection | Ctrl+Shift+I |
| Preview pane | Ctrl+Shift+P |
| New folder | Ctrl+Shift+N |
| Move to Recycle Bin / delete permanently | Delete / Shift+Delete |
| Undo / redo | Ctrl+Z / Ctrl+Y |
| Search | Ctrl+F |
| Quick preview | Space |
| List / Icons / Columns / Gallery | Ctrl+1 / 2 / 3 / 4 |
| New tab / close tab / next tab | Ctrl+T / Ctrl+W / Ctrl+Tab |
| Settings | Ctrl+, |

## Build

Binder uses C#, WinUI 3 and .NET 10 and runs on Windows 11 x64. With the .NET 10 SDK installed,
run it from the repository root:

```powershell
dotnet run --project src/Binder              # run
dotnet run --project src/Binder -- C:\Users  # run, opening a folder
dotnet test tests/Binder.Core.Tests          # unit tests
.\build.ps1                                  # self-contained publish into dist\win-x64
.\version.ps1                                # check the version
.\installer.ps1                              # build dist\installer\Binder-Setup-<version>.exe (needs ..\Forge)
.\tools\make-icon.ps1                        # redraw the app icon (-Preview sheet.png compares variants)
```

## Roadmap

Binder is being built in phases, each tested before the next starts.

1. **Browse** — done: sidebar, list view, path bar, live updates.
2. **Operate** — done: copy, move, rename, delete to the Recycle Bin with undo, drag and drop, the
   Windows right-click menu.
3. **Find & places** — done: search, Recents, network, Recycle Bin, ZIP folders, favorites.
4. **Views & polish** — done: icon, column and gallery views, quick preview, tags, tabs, settings,
   and an optional switch to make Binder your default file manager.
5. **Ship** — done: a Forge installer; uninstalling always restores File Explorer.

## License

MIT, see [LICENSE.txt](LICENSE.txt).
