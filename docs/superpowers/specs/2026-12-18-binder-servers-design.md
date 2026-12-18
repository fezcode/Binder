# Binder Servers (SSH/SFTP) — design

## Intent

Reach remote servers over SSH from inside Binder and work with their files the way you work with local ones:
browse a server folder in any view, copy and move between the PC and a server (or between servers), and rename,
delete and make folders on the server. Remote transfers are Binder operations: progress row, details modal with the
speed graph, start/done toasts, problem reports, conflict prompts.

The user is security-conscious ("every day another CVE"): the feature must be safe by construction, and it must be
possible to switch it off completely so that, while off, none of its code or its SSH library runs.

## Goals

- A **Servers** section in the sidebar listing saved servers; each opens like a folder.
- Server locations as strings like every other place: `sftp://user@host:port/abs/path` (port omitted when 22). Typed
  in the address bar, pinned, kept in history, opened in a new window.
- All four views, sort and grouping work on a server folder (rows come from SFTP attributes: name, size, modified,
  kind from the extension, folder/link flags, hidden = name starts with ".").
- Copy and move: PC → server, server → PC, server → same server, server → other server. By copy/paste, drag and drop
  *within Binder* (and drops from Explorer onto a server folder). (Binder has no Copy To/Move To command; none is
  added here.)
- On the server: Rename, Delete (permanent, with a danger modal saying it can't be undone), New Folder.
- Every remote action runs through `OperationsController` as a Binder operation, with the existing UI.
- Settings > Servers: the master switch, and add/edit/remove servers.
- Sign-in with the user's OpenSSH key files (`~/.ssh/id_ed25519`, `id_ecdsa`, `id_rsa`, or a key file chosen per
  server; passphrase-protected keys prompt) or with a password.

## Non-goals (v1)

- Opening/editing remote files in place. Double-click on a remote file downloads it to a temporary folder and opens
  that copy read-only (read-only attribute set); changes are not sent back.
- Dragging remote items out of Binder to Explorer or the desktop (needs virtual file contents).
- Thumbnails, Quick Look and the preview pane for remote files (icon by extension only).
- Search inside a server, tags on remote items, Undo for remote actions (they are not added to `UndoHistory`).
- ssh-agent, Windows Hello/FIDO keys, `~/.ssh/config` parsing, jump hosts, port forwarding, a terminal.
- Watching remote folders for changes: a server folder refreshes on F5, on reopening, and after Binder's own
  operations on it.

## Anti-goals (a failure even if it works)

- Binder trusting anything the server says about names or paths: a server must never be able to make Binder write
  outside the destination the user chose.
- Connecting to a server whose identity wasn't checked, or silently accepting a changed host key.
- SSH code or the SSH library loaded, or any network connection made, while Servers is off.
- A local-to-local copy behaving differently from today.
- Passwords or passphrases written to disk in plain text.

## Constraints

- WinUI 3 / .NET 10 / unpackaged, as the rest of Binder. Every dialog is a `Modal` (never `ContentDialog`).
- Library: **SSH.NET** (`SSH.NET` on NuGet), version **2026.0.1 or later** (earlier versions have
  CVE-2026-48798, CVE-2026-85756, CVE-2026-150233). A test fails if the referenced version is older.
- **SFTP only.** `ScpClient` and `SshClient.RunCommand` are never used (the three CVEs are all in the SCP path,
  and running remote shell commands is a second attack surface). A test scans the assembly's references to
  `ScpClient`/`SshCommand` and fails if any exist.
- Settings live in `%APPDATA%\fezcode\Binder\settings.json` like the rest; tests use `BINDER_SETTINGS`.
- Binder's rule "never implement our own copy/move/delete byte-shuffling" stays for local→local. Remote operations
  are the documented exception (AGENTS.md gets a section), because Windows' `IFileOperation` can't reach an SFTP
  server.

## Approaches considered

1. **A virtual location backed by SSH.NET SFTP (chosen).** Same pattern as ZIP browsing and This PC: a location
   string, a reader, and operations routed by location kind. Servers are first-class places.
2. **Map the server as a Windows drive** (SSHFS-Win / WinFsp). Every view and Explorer would see it for free, but it
   needs a third-party kernel driver installed — a security cost of its own — and Binder loses control of progress
   and conflicts. Rejected.
3. **Separate send/fetch dialogs driving `scp.exe`/`sftp.exe`.** Uses OpenSSH's faster transfers, but no listing
   API, progress only by scraping terminal output, servers second-class. Rejected; `scp.exe` may come back later as
   a fast path for very large single files if SSH.NET proves too slow, behind the same operation model.

## How it works (decided)

### The switch

- `BinderSettings.ServersEnabled`, **off by default**. Settings > Servers has the switch at the top.
- All SSH code lives in a new project **`Binder.Remote`** (references SSH.NET; Core types only through interfaces
  defined in Core). The app calls into it only when the switch is on, so with it off neither `Binder.Remote.dll` nor
  `Renci.SshNet.dll` is loaded (.NET loads assemblies on first use). A test starts a `BINDER_INSTANCE` Binder with
  Servers off, opens This PC and a folder, and asserts (through a test-only pipe/env hook) that neither assembly is in
  the process.
- Turning it off: if a remote operation is running, a modal asks first ("Stop the transfer and turn off Servers?");
  then all connections close, the sidebar section, `sftp://` history entries in menus and Servers menu items
  disappear, and a window showing a server folder goes to the start folder. Typing `sftp://…` while off shows
  "Servers are turned off" with a button to Settings. Saved servers stay in settings.

### Saved servers

`BinderSettings.Servers`: a list of `{ Name, Host, Port (22), User, KeyFile (null = try the defaults), StartPath
(null = the login folder) }`. No secrets in the list. Add/Edit is a `Modal` with those fields and a "Test Connection"
button. The sidebar shows each server by Name; right-click: Open in New Window, Edit, Disconnect, Remove.

### Identity checks (host keys)

- Reads `%USERPROFILE%\.ssh\known_hosts` (plain and hashed `|1|salt|hash` entries, `[host]:port` form, ed25519,
  ecdsa-sha2-nistp256/384/521, rsa-sha2-256/512; `@revoked` lines refuse; `@cert-authority` lines ignored).
- Key known and matches → connect. Unknown host → a modal shows the host, key type and SHA256 fingerprint (as `ssh`
  prints it); **Trust** appends a line to `known_hosts` in OpenSSH format (so the user's `ssh` agrees), **Cancel**
  aborts. Key present but **different** → refuse with a danger modal explaining a possible attack and how to fix it
  (`ssh-keygen -R host`); Binder offers no override.

### Signing in

- Key auth first: the server's KeyFile, else `id_ed25519`, `id_ecdsa`, `id_rsa` in `~/.ssh` (those that exist).
  An encrypted key asks for its passphrase in a `Modal`. Then password, asked in a `Modal`, if the server allows it.
  Both the `password` and `keyboard-interactive` methods are supported (many Linux servers offer only the latter);
  each keyboard-interactive prompt is shown with the server's prompt text. No answer is remembered.
- Passwords, key passphrases and keyboard-interactive answers are **never remembered**, not on disk and not in
  memory beyond the sign-in that uses them (the user's decision). Every sign-in asks again. Key auth with an
  unencrypted key (the user's normal setup) asks nothing.

### Connections

- `RemoteSession` per server: **one** signed-in connection shared by browsing and operations (SSH.NET's
  `SftpClient` allows concurrent requests), so a password-only server asks once per connection, not once per
  operation. Keep-alive every 30 s; a connection closes after 10 minutes with no window showing that server and no
  operation using it, and the next use signs in again (asking again if it needs a secret). A dropped connection
  reconnects once (signing in again, so a secret is asked again), then fails with a problem report.
- All network work is off the UI thread and cancellable; a folder read that takes over 0.5 s shows the existing
  loading state; a read that fails shows a status page ("Couldn't reach host: …", Try Again).

### Reading folders

`LocationReader` gains `LocationKind.Remote` (the existing `LocationKind.Server` is SMB `\\server` and stays). Rows
are `FileEntry` with the remote path as path; symlinks show with the link overlay, their target's type when
resolvable. Names failing the safety check (below) are still shown but greyed and can't be acted on (rare: names
with `/` can't exist; the check matters mostly for transfers).

### Name safety (Binder's own defence, independent of the library)

`RemoteNames` (Core, pure, heavily tested):
- A remote name is valid only if it is non-empty, not `.`/`..`, and contains no `/` or NUL.
- Every remote path Binder builds is the parent path + `/` + a validated name; never a server-supplied path.
- Before any local write, the local target is `Path.GetFullPath(Path.Combine(dest, name))` and must start with
  `dest + "\"` — otherwise the item is refused and reported.
- Names that are valid on the server but not on Windows (`: * ? " < > |`, trailing dot/space, `CON`, `NUL`, `COM1`…,
  control characters) are **skipped and reported** in the problem modal, never renamed silently.
- Tests feed a fake server listing with `../x`, `/etc/passwd`, `a/b`, `..`, `C:x`, `CON`, `x.`, names with NUL, and
  assert nothing is written outside a temp destination.

### Operations

All through `OperationsController`, same queue (one operation at a time), rows, details, toasts, stall watch (every
progress callback is a sign of life), problem modal:

- **Upload (PC → server)** and **download (server → PC)**: per file, write to a temporary name `name.binderpart`
  beside the target, then rename into place; a cancelled or failed item deletes its part file. Folders are walked
  recursively; symlinked folders are **not** followed (reported as skipped) to avoid loops.
- **Conflicts**: planned up front with `ConflictPlanner` (Replace / Keep Both / Skip, same modal) against the
  destination's listing; only items resolved as Replace overwrite. Two remote names differing only by case clash on
  Windows and go through the same planner.
- **Move** across machines = copy, then remove each source item only after its copy completed with the expected
  size. Local sources go to the **Recycle Bin** through the existing `IFileOperation` delete (an item that can't be
  recycled stays and is reported; it is never deleted permanently by a move). Remote sources are deleted (servers
  have no bin) — the move's confirmation doesn't change, since the data now exists at the destination. Move within one server = SFTP rename. Copy within a server or between servers streams through Binder
  (download stream → upload stream, no temp file).
- **Delete on a server**: permanent; danger modal "Delete N items from host? This can't be undone." Recursive,
  links deleted as links.
- **Rename / New Folder** on a server: SFTP rename/mkdir; name rules as above.
- Progress: bytes from SSH.NET's callbacks; the total from walking the sources first (feeds `OperationStats`).
- Local files written by downloads keep the remote modified time; Mark-of-the-Web (`Zone.Identifier`, zone 3) is
  added to downloaded files like a browser download (`MarkOfTheWeb` exists).

### Where it plugs in

- `Location` (Core): `sftp://` parse/format, `KindOf` → `Remote`, `Title` (`user@host` at the root, folder name
  below), `IsWritable` true for remote folders.
- `LocationReader`, sidebar model (Servers section after Network, only when enabled), path bar (segments per remote
  folder), `DropRules`/paste/Copy To routing by source and destination kind.
- Hisashi menubar: Servers items follow the switch.

## Calls I made (not discussed — check these)

- Off by default; saved servers survive switching off.
- Trusting a new host key writes to the user's real `known_hosts`, like `ssh` does.
- Host-key mismatch has no override inside Binder.
- Windows-invalid remote names are skipped and reported, not renamed.
- Downloaded files get Mark-of-the-Web.
- Double-click on a remote file opens a read-only temporary copy.
- Symlinked folders aren't followed in recursive copies or deletes.
- Remote actions aren't undoable in v1.
- Moving PC → server sends the local originals to the Recycle Bin (never deletes them permanently).
- Keyboard-interactive sign-in is supported.
- One shared connection per server for browsing and transfers.

## Decided by the user

- Passwords and passphrases are never remembered; every sign-in asks. The user signs in with keys already in
  `known_hosts`/`~/.ssh`, so in practice nothing is asked.

## Left to the builder

- "Test Connection" runs inside the Add/Edit Server modal, and its host-key and passphrase prompts are shown inside
  that same modal (a second `Modal` on a window waits for the first to close, so it can't open one).
- Exact layout of the Settings > Servers pane and the Add Server modal (follow existing panes and `Modal`).
- Integration testing: logic is tested against an in-memory fake of the SFTP interface; end-to-end tests run against
  a local SFTP server in Docker (Docker Desktop is installed) only when `BINDER_TEST_SFTP=1`, and clean up the
  container they started.
- Icons/glyphs for the Servers section and remote rows.
- Buffer sizes and parallelism of SSH.NET transfers, within "progress reported at least every second".
