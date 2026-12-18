# Binder Servers (SSH/SFTP) Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Browse SFTP servers as folders in Binder and copy/move/rename/delete/make folders on them as Binder operations, behind a master switch that keeps all SSH code unloaded while off.

**Architecture:** Core gets everything testable without a network: `sftp://` locations, name safety, `known_hosts`, settings, an `IRemoteFs` interface, a reader and a transfer engine that works over "endpoints" (local folder or remote fs) and is tested against an in-memory fake. A new `Binder.Remote` project is the only code that references SSH.NET (connector, `IRemoteFs` over `SftpClient`, session pool). The app reaches `Binder.Remote` only through one non-inlined gate that is called only while `ServersEnabled` is on.

**Tech Stack:** C# / .NET 10, WinUI 3 (Windows App SDK 1.8), SSH.NET ≥ 2026.0.1, xUnit.

**Spec:** `docs/superpowers/specs/2026-12-18-binder-servers-design.md`

## Global Constraints

- SSH.NET (`SSH.NET` NuGet) version **2026.0.1 or later**; referenced only from `src/Binder.Remote`.
- **SFTP only:** no `ScpClient`, no `SshClient`, no `RunCommand`/`SshCommand` anywhere.
- With `ServersEnabled` off (the default), `Binder.Remote.dll` and `Renci.SshNet.dll` are never loaded and no connection is made.
- Passwords, passphrases and keyboard-interactive answers are never stored — not on disk, not in memory past the sign-in using them.
- Host keys are checked against `%USERPROFILE%\.ssh\known_hosts`; unknown → ask (Trust appends an OpenSSH line), changed or `@revoked` → refuse, no override.
- Every remote path is built as parent + `/` + validated name; every local write target must resolve inside the destination folder.
- Windows-invalid remote names are skipped and reported, never renamed.
- Local → local operations are unchanged (still `IFileOperation`). Local sources of a move to a server go to the Recycle Bin via the existing `ShellFileOperation.DeleteAsync(permanent: false)`.
- Every dialog is a `Modal` (`Operations/Dialogs.cs`), never `ContentDialog`. A second modal on a window waits for the first.
- Test runs of the app: `BINDER_INSTANCE=.test` and `BINDER_SETTINGS=<scratch>\settings.json`; stop only processes the test started.
- Existing `LocationKind.Server` (SMB `\\server`) stays; the new kind is `LocationKind.Remote`.
- Commits end with `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>`; never push.

## Review Focus

1. Server listing with hostile names (`..`, `a/b`, `/etc/x`, NUL, `CON`, `x.`, names differing only by case) during a *recursive* download — nothing written outside the destination, invalid ones reported (Task 5 test `Download_HostileNames_NeverEscapeAndAreReported`).
2. A cancelled or failed transfer leaves no half file under the real name (only `.binderpart`, removed) on either side (Task 5 test `Cancel_MidFile_LeavesNoPartialOrPartFile`).
3. Move PC → server where one upload fails: that local source stays, others go to the bin (Task 5 test `Move_FailedItem_KeepsItsSource`; Task 9 wiring).
4. Connection drop mid-browse or mid-transfer: one reconnect, then a problem report, never a hang (Task 6 test `Session_DropsOnce_ReconnectsThenFails` against the fake socket-close; Task 10 docker run).
5. Turning Servers off while a window shows a server folder or a transfer runs (Task 7/8 steps + Task 10 check).

---

### Task 1: `sftp://` locations

**Files:**
- Create: `src/Binder.Core/Remote/RemoteLocation.cs`
- Modify: `src/Binder.Core/Places/Location.cs`
- Test: `tests/Binder.Core.Tests/Remote/RemoteLocationTests.cs`

**Interfaces:**
- Produces: `public sealed record RemoteLocation(string? User, string Host, int Port, string Path)` in `Binder.Core.Remote` with
  `static RemoteLocation? Parse(string location)`, `string Format()`, `string Server` (`user@host[:port]`, the session key, lower-case host),
  `RemoteLocation Child(string validatedName)`, `RemoteLocation? Parent` (null at `/`), `string Name` (last segment, `""` at `/`).
  `Path` is always absolute POSIX, no trailing `/` except root, `//` collapsed, `.`/`..` segments rejected by `Parse` (returns null).
- Produces: `LocationKind.Remote`; `Location.IsRemote(string)`; `KindOf` → `Remote` for `sftp://`; `IsVirtual` true; `IsWritable` true for `Remote`;
  `Title` → `user@host` at `/`, else the last segment.

- [ ] **Step 1: Write failing tests**

```csharp
[Theory]
[InlineData("sftp://me@example.com/home/me", "me", "example.com", 22, "/home/me")]
[InlineData("sftp://me@example.com:2222/", "me", "example.com", 2222, "/")]
[InlineData("sftp://example.com", null, "example.com", 22, "/")]
[InlineData("sftp://me@[::1]:2200/a//b/", "me", "::1", 2200, "/a/b")]
[InlineData("SFTP://me@Example.COM/x y", "me", "Example.COM", 22, "/x y")]
public void Parse_ReadsUserHostPortPath(string text, string? user, string host, int port, string path) { ... }

[Theory]
[InlineData("sftp://")] [InlineData("sftp://me@/x")] [InlineData("sftp://h:0/")] [InlineData("sftp://h:70000/")]
[InlineData("sftp://h/a/../b")] [InlineData("sftp://h/./a")] [InlineData("ssh://h/")] [InlineData(@"C:\x")]
public void Parse_RefusesWhatIsNotAPlainServerPath(string text) => Assert.Null(RemoteLocation.Parse(text));

[Fact] public void Format_RoundTrips_AndOmitsPort22() // "sftp://me@h/a" and "sftp://me@h:2222/a"; IPv6 host re-bracketed
[Fact] public void ChildAndParent_WalkTheTree()      // Child("b") of /a = /a/b; Parent of /a/b = /a; Parent of / = null
[Fact] public void Location_KnowsRemotePlaces()      // KindOf = Remote, IsVirtual, IsWritable, Title "me@h" at root and "b" below
```

- [ ] **Step 2: Run** `dotnet test tests/Binder.Core.Tests --filter RemoteLocationTests` — Expected: build FAIL (`RemoteLocation` missing).
- [ ] **Step 3: Implement** `RemoteLocation` and the `Location` changes (scheme match is case-insensitive; `Format` writes lower-case `sftp://`).
- [ ] **Step 4: Run** the filter, then the whole suite (`dotnet test tests/Binder.Core.Tests`) — Expected: PASS, nothing else broke (search the app for `switch` on `LocationKind` that now needs a `Remote` arm only if the build warns).
- [ ] **Step 5: Commit** `Add sftp:// locations`.

### Task 2: Remote name safety

**Files:**
- Create: `src/Binder.Core/Remote/RemoteNames.cs`
- Test: `tests/Binder.Core.Tests/Remote/RemoteNamesTests.cs`

**Interfaces:**
- Produces (static class `RemoteNames`):
  `bool IsValid(string name)` — non-empty, not `.`/`..`, no `/`, no `\0`.
  `string? WindowsProblem(string name)` — null when usable as a Windows file name, else a short reason (`"has a character Windows can't use (:)"`, `"ends with a dot or space"`, `"is a name Windows reserves (CON)"`, `"has a control character"`). Reserved: CON PRN AUX NUL COM1–9 LPT1–9, with or without extension, any case.
  `string? LocalTarget(string destinationFolder, string name)` — `Path.GetFullPath(Path.Combine(dest, name))` when `IsValid && WindowsProblem == null` and the result's parent equals the full destination path (ordinal-ignore-case); else null.

- [ ] **Step 1: Write failing tests**

```csharp
[Theory] [InlineData("..")] [InlineData(".")] [InlineData("")] [InlineData("a/b")] [InlineData("a\0b")]
public void Invalid_RemoteNames(string n) => Assert.False(RemoteNames.IsValid(n));

[Theory] [InlineData("a:b")] [InlineData("x.")] [InlineData("x ")] [InlineData("CON")] [InlineData("con.txt")] [InlineData("COM1")] [InlineData("a*b")] [InlineData("tab\tname")]
public void WindowsProblem_NamesTheReason(string n) => Assert.NotNull(RemoteNames.WindowsProblem(n));

[Theory] [InlineData("..")] [InlineData(@"..\x")] [InlineData(@"C:\Windows\x")] [InlineData(@"\\srv\s\x")] [InlineData("C:x")] [InlineData("a/b")]
public void LocalTarget_NeverLeavesTheDestination(string n) => Assert.Null(RemoteNames.LocalTarget(@"D:\Dest", n));

[Fact] public void LocalTarget_IsTheChildForAnOrdinaryName() // "report.pdf" -> D:\Dest\report.pdf; ".bashrc" allowed
```

- [ ] **Step 2: Run** `--filter RemoteNamesTests` — Expected: FAIL (missing type).
- [ ] **Step 3: Implement** `RemoteNames`.
- [ ] **Step 4: Run** — Expected: PASS.
- [ ] **Step 5: Commit** `Add remote name safety checks`.

### Task 3: known_hosts

**Files:**
- Create: `src/Binder.Core/Remote/KnownHosts.cs`
- Test: `tests/Binder.Core.Tests/Remote/KnownHostsTests.cs`

**Interfaces:**
- Produces: `public enum HostKeyStatus { Known, Unknown, Changed, Revoked }`;
  `public sealed class KnownHosts(string file)` with `static string DefaultFile` (`%USERPROFILE%\.ssh\known_hosts`, overridable by env `BINDER_TEST_KNOWN_HOSTS`),
  `HostKeyStatus Check(string host, int port, string keyType, byte[] key)`, `void Add(string host, int port, string keyType, byte[] key)` (appends `host keytype base64` or `[host]:port …` for port ≠ 22, creating the folder/file if missing, preserving a missing final newline),
  `static string Fingerprint(byte[] key)` → `SHA256:` + unpadded base64 of SHA-256.
- Matching: host patterns are comma lists; `[host]:port`; hashed `|1|salt|hash` (HMAC-SHA1 of the `host` or `[host]:port` string keyed by salt); `*`/`?` wildcards and `!` negation; `@revoked` → Revoked if the key matches; `@cert-authority` lines ignored. Known if any line for the host has this type and key; Changed if lines for the host with the same key type exist but none matches; else Unknown. Comments and blank lines skipped; malformed lines ignored.

- [ ] **Step 1: Write failing tests** — fixtures built in the test with fixed key bytes:
  `Plain_HostAndKey_IsKnown`, `PortForm_OnlyMatchesThatPort`, `Hashed_Entry_Matches` (hash computed in test from salt), `DifferentKeySameType_IsChanged`,
  `OtherKeyTypeOnly_IsUnknown`, `Revoked_Refuses`, `Wildcard_AndNegation`, `Add_AppendsOpenSshLine_AndThenIsKnown` (port 22 → `h ssh-ed25519 AAAA…`; port 2222 → `[h]:2222 …`),
  `Fingerprint_MatchesOpenSsh` (known vector: key bytes of a fixed ed25519 public key and the fingerprint `ssh-keygen -lf` printed for it — generate once with the local `ssh-keygen` and paste both into the test).
- [ ] **Step 2: Run** `--filter KnownHostsTests` — Expected: FAIL.
- [ ] **Step 3: Implement** `KnownHosts`.
- [ ] **Step 4: Run** — Expected: PASS.
- [ ] **Step 5: Commit** `Read and extend known_hosts`.

### Task 4: Settings, the remote file-system interface and reading folders

**Files:**
- Create: `src/Binder.Core/Remote/IRemoteFs.cs`, `src/Binder.Core/Remote/RemoteReader.cs`
- Modify: `src/Binder.Core/Settings/BinderSettings.cs`, `src/Binder.Core/Places/LocationReader.cs`
- Create (test helper): `tests/Binder.Core.Tests/Remote/FakeRemoteFs.cs`
- Test: `tests/Binder.Core.Tests/Remote/RemoteReaderTests.cs`, `tests/Binder.Core.Tests/Remote/ServerSettingsTests.cs`

**Interfaces:**
- Produces in `Binder.Core.Remote`:
  ```csharp
  public sealed record RemoteItem(string Name, bool IsFolder, bool IsLink, long Size, DateTime Modified);
  public interface IRemoteFs : IAsyncDisposable
  {
      string HomePath { get; }                                                        // the login folder
      Task<IReadOnlyList<RemoteItem>> ListAsync(string path, CancellationToken ct);   // never "." or ".."
      Task<RemoteItem?> StatAsync(string path, CancellationToken ct);                 // null = missing; follows links
      Task<Stream> OpenReadAsync(string path, CancellationToken ct);
      Task<Stream> CreateAsync(string path, CancellationToken ct);                    // create or truncate
      Task RenameAsync(string from, string to, CancellationToken ct);                 // fails if `to` exists
      Task DeleteFileAsync(string path, CancellationToken ct);                        // also removes a link itself
      Task DeleteFolderAsync(string path, CancellationToken ct);                      // empty folder only
      Task CreateFolderAsync(string path, CancellationToken ct);
      Task SetModifiedAsync(string path, DateTime modifiedUtc, CancellationToken ct);
  }
  public sealed class RemoteException(string message, Exception? inner = null) : Exception(message, inner); // what the user is shown
  public interface IRemotePrompts
  {
      Task<bool> TrustNewHostAsync(string host, int port, string keyType, string fingerprint);
      Task HostChangedAsync(string host, int port, string keyType, string fingerprint);
      Task<string?> AskSecretAsync(string server, string prompt, bool echo);        // null = cancelled
  }
  public interface IRemoteConnector { Task<IRemoteFs> OpenAsync(RemoteLocation where, ServerEntry? saved, IRemotePrompts prompts, CancellationToken ct); }
  public static class RemoteReader { Task<ReadResult> ReadAsync(IRemoteFs fs, RemoteLocation folder, bool showHidden, IKindProvider kinds, CancellationToken ct); }
  ```
- Produces in settings: `public sealed record ServerEntry(string Name, string Host, int Port = 22, string? User = null, string? KeyFile = null, string? StartPath = null)`;
  `BinderSettings.ServersEnabled` (bool, default false), `BinderSettings.Servers` (`List<ServerEntry>`, default empty), `ServerEntry? FindServer(RemoteLocation)` (host case-insensitive + port + user when set), `static RemoteLocation RootOf(ServerEntry)` (path `/`).
- Produces: `LocationReader` gains `public Func<RemoteLocation, bool, CancellationToken, Task<ReadResult>>? Remote { get; set; }`; `LocationKind.Remote` → `Remote` when set, else `ReadResult.Failed("Servers are turned off. Turn them on in Settings > Servers.")`.
- `FakeRemoteFs` (test helper): in-memory tree, case-sensitive names, can hold any name (including hostile ones), `FailOn(path)`, `ThrowAfterBytes(path, n)`, records calls.

- [ ] **Step 1: Write failing tests**
  `RemoteReader`: `Rows_HavePathNameSizeModifiedKind` (path = `sftp://me@h/dir/name`), `DotFiles_AreHidden_AndLeftOutUnlessShown`, `Links_ToFolders_AreFolders` (IsLink + StatAsync says folder), `InvalidNames_AreLeftOut` (`a/b`, `..` from a hostile listing), `MissingFolder_IsNotFound`, `RemoteException_IsAnErrorWithItsMessage`.
  Settings: `Defaults_ServersOff_NoServers`, `Servers_RoundTripThroughTheFile_WithoutSecrets` (JSON has no "Password"/"Passphrase" keys), `FindServer_MatchesHostPortUser`.
  `LocationReader`: `RemotePlace_WhenOff_SaysServersAreOff`.
- [ ] **Step 2: Run** `--filter "RemoteReaderTests|ServerSettingsTests"` — Expected: FAIL.
- [ ] **Step 3: Implement** the types, the settings properties, `RemoteReader` (kind via `IKindProvider.KindOf(name, isFolder)`, hidden = leading dot), and the `LocationReader` hook.
- [ ] **Step 4: Run** filter + whole suite — Expected: PASS.
- [ ] **Step 5: Commit** `Remote folder reading and server settings`.

### Task 5: The transfer engine

**Files:**
- Create: `src/Binder.Core/Remote/Endpoints.cs` (`ITransferEndpoint`, `LocalEndpoint`, `RemoteEndpoint`), `src/Binder.Core/Remote/RemoteTransfer.cs`, `src/Binder.Core/Remote/RemoteActions.cs`
- Modify: `src/Binder.Core/Places/MarkOfTheWeb.cs` (add `static void MarkDownloaded(string file, string? from)` writing `[ZoneTransfer] ZoneId=3` + `HostUrl=<from>`)
- Test: `tests/Binder.Core.Tests/Remote/RemoteTransferTests.cs`, `tests/Binder.Core.Tests/Remote/RemoteActionsTests.cs`

**Interfaces:**
- Consumes: Tasks 1, 2, 4; `IClashResolver`, `Clash`, `Resolution`, `TransferKind`, `Names.CopyName/KeepBothName`, `OpProgress`, `OpResult`, `OpFailure`.
- Produces:
  ```csharp
  public static class RemoteTransfer
  {
      // sources: local paths or sftp:// locations (one kind of source per call); destination: local folder or sftp:// folder.
      // open: gives the IRemoteFs for a RemoteLocation's server (the caller owns sessions).
      Task<RemoteTransferResult> RunAsync(TransferKind kind, IReadOnlyList<string> sources, string destination,
          Func<RemoteLocation, CancellationToken, Task<IRemoteFs>> open, IClashResolver resolver,
          IProgress<OpProgress>? progress, CancellationToken ct);
  }
  public sealed record RemoteTransferResult(OpResult Result, IReadOnlyList<string> LocalSourcesToRecycle);
  public static class RemoteActions
  {
      Task<OpResult> DeleteAsync(IRemoteFs fs, IReadOnlyList<RemoteLocation> items, IProgress<OpProgress>? progress, CancellationToken ct);
      Task<OpResult> RenameAsync(IRemoteFs fs, RemoteLocation item, string newName, CancellationToken ct);  // Done = (old, new location)
      Task<OpResult> NewFolderAsync(IRemoteFs fs, RemoteLocation parent, CancellationToken ct);            // "untitled folder", "untitled folder 2"…
  }
  ```
- Rules the engine follows (spec "Operations"):
  1. Walk sources first (sizes → `TotalWork`, counts → `TotalItems`); links to folders are not followed (failure "is a link to a folder; links aren't followed"); links to files copy the target.
  2. Plan clashes up front against the destination listing with the same semantics as `ConflictPlanner` (same-folder copy → `CopyName`; Keep Both → `KeepBothName`; folder onto folder merges and asks inner clashes; Replace only file-over-file). Names compare case-insensitively when the destination is local, ordinally when remote. "You can't copy/move a folder into itself" for a remote folder into its own subtree.
  3. Each name crossing to a local destination goes through `RemoteNames.LocalTarget`; null → failure with `WindowsProblem` or "isn't a safe name", item skipped. Each remote child name must pass `RemoteNames.IsValid`.
  4. Each file is written to `<name>.binderpart` in the destination folder, then renamed into place (Replace: delete the existing file first, then rename). On failure/cancel the part file is deleted. Progress reported at least once per 1 MB and per file with `CurrentName`.
  5. Downloaded files get the remote modified time and `MarkOfTheWeb.MarkDownloaded(file, location)`; uploaded files get `SetModifiedAsync` of the local time.
  6. Move within one server (same `Server`) = `RenameAsync` per top-level item (clash plan still applies). Move across = copy then remove each source only after its copy completed with the expected size: remote sources deleted (files then emptied folders), local sources returned in `LocalSourcesToRecycle` (top-level items whose whole subtree arrived).
  7. Copy within a server or between servers streams `OpenReadAsync` → `CreateAsync` (no temp file).
  8. `OperationCanceledException` propagates after cleanup; `Result.Cancelled` true when it was cancelled after some work.

- [ ] **Step 1: Write failing tests** (FakeRemoteFs + `TempTree` for the local side; a scripted `IClashResolver`):
  `Upload_FileAndFolder_ArrivesWithTimes`, `Download_FileAndFolder_ArrivesMarked` (Zone.Identifier stream present),
  `Download_HostileNames_NeverEscapeAndAreReported` (listing with `..`, `a/b`, `CON`, `x.`, `a:b`, `\0`; assert nothing exists outside the temp destination and each invalid name is a failure),
  `Download_CaseTwins_GoThroughTheClashPrompt`, `Clash_Replace_OnlyOverwritesWhatWasAnswered`, `Clash_KeepBoth_UsesKeepBothName`, `CopyIntoSameRemoteFolder_MakesACopyName`,
  `FolderIntoItself_IsRefused`, `Cancel_MidFile_LeavesNoPartialOrPartFile` (fake throws after N bytes, then cancel; neither `name` nor `name.binderpart` exists on either side),
  `Move_WithinServer_Renames`, `Move_AcrossServers_DeletesSourcesAfterCopy`, `Move_Upload_ReturnsLocalSourcesToRecycle`, `Move_FailedItem_KeepsItsSource`,
  `LinkToFolder_IsNotFollowed_AndReported`, `Progress_ReportsBytesAndItems`.
  `RemoteActions`: `Delete_RecursesAndRemovesLinksAsLinks`, `Delete_PartialFailure_IsReported`, `Rename_RefusesInvalidNames_AndExistingTargets`, `NewFolder_PicksAFreeName`.
- [ ] **Step 2: Run** `--filter "RemoteTransferTests|RemoteActionsTests"` — Expected: FAIL.
- [ ] **Step 3: Implement** endpoints, engine and actions to the rules above (local endpoint uses `FileStream`/`Directory` — the documented exception to the IFileOperation rule).
- [ ] **Step 4: Run** filter + whole suite — Expected: PASS.
- [ ] **Step 5: Commit** `Remote transfer engine`.

### Task 6: `Binder.Remote` — SSH.NET behind the interfaces

**Files:**
- Create: `src/Binder.Remote/Binder.Remote.csproj` (same TFM/min version as Core; `PackageReference SSH.NET 2026.0.1`; references Core), `src/Binder.Remote/SftpConnector.cs`, `src/Binder.Remote/SftpRemoteFs.cs`, `src/Binder.Remote/RemoteSessions.cs`
- Modify: `Binder.slnx`, `tests/Binder.Core.Tests/Binder.Core.Tests.csproj` (reference Binder.Remote)
- Test: `tests/Binder.Core.Tests/Remote/RemoteGuardTests.cs`, `tests/Binder.Core.Tests/Remote/RemoteSessionsTests.cs`, `tests/Binder.Core.Tests/Remote/SftpIntegrationTests.cs`

**Interfaces:**
- Consumes: Task 3 `KnownHosts`, Task 4 interfaces.
- Produces: `public sealed class SftpConnector(KnownHosts hosts) : IRemoteConnector`;
  `public sealed class RemoteSessions(IRemoteConnector connector, Func<IRemotePrompts> prompts, TimeSpan idle)` with
  `Task<IRemoteFs> GetAsync(RemoteLocation where, ServerEntry? saved, CancellationToken ct)` (one shared connection per `Server`; concurrent first callers share one sign-in),
  `IDisposable Hold(string server)` (a window showing it or a running operation; idle timer runs only with no holds), `Task DisconnectAsync(string server)`, `Task CloseAllAsync()`.
  Default `idle` = 10 minutes. The fs returned by `GetAsync` reconnects once on a dropped connection (signing in again) and then throws `RemoteException("The connection to <server> was lost.")`.
- Connector behaviour: host-key check in `HostKeyReceived` (block until `IRemotePrompts` answers; set `CanTrust` only for Known or trusted-and-added); auth methods in order: KeyFile (or `~/.ssh/id_ed25519`, `id_ecdsa`, `id_rsa` that exist; encrypted → `AskSecretAsync(..., "Passphrase for <file>", echo:false)`), then `password` and `keyboard-interactive` (each prompt → `AskSecretAsync` with the server's text and echo flag). Secrets go straight into the auth method and the local variable is cleared; nothing caches them. User = `where.User ?? saved?.User ?? Environment.UserName`. Keep-alive 30 s; connect timeout 15 s. `HomePath` = `client.WorkingDirectory` after connect. Errors map to `RemoteException` with plain messages ("Couldn't reach host:22 (timed out)", "The server refused every sign-in method", "Permission denied: /path").

- [ ] **Step 1: Write failing tests**
  `RemoteGuardTests`: `SshNet_IsAtLeast_2026_0_1` (parse the `SSH.NET` PackageReference version in `src/Binder.Remote/Binder.Remote.csproj`, compare with `Version`), `NoScpOrShellCommands` (no `ScpClient`, `SshClient`, `RunCommand`, `SshCommand`, `CreateCommand` in any `src/**/*.cs`), `OnlyBinderRemote_ReferencesSshNet` (no other csproj contains `SSH.NET`).
  `RemoteSessionsTests` (fake connector counting opens): `SameServer_SharesOneConnection`, `ConcurrentFirstUse_SignsInOnce`, `Idle_ClosesAfterTimeout_OnlyWithoutHolds` (idle = 100 ms), `Session_DropsOnce_ReconnectsThenFails`.
  `SftpIntegrationTests` (skip unless `BINDER_TEST_SFTP=1`): starts `docker run -d --rm -p 127.0.0.1:2222:22 atmoz/sftp` with a generated ed25519 key mounted for user `tester`, temp `known_hosts`; `UnknownHost_AsksThenTrustAppends`, `ChangedHost_Refuses`, `ListUploadDownload_RoundTrip` (via `RemoteTransfer` with a 5 MB file, bytes equal), `Password_IsAskedEveryTime` (two connects → prompt called twice). Disposes by `docker rm -f <id it started>`.
- [ ] **Step 2: Run** `--filter "RemoteGuardTests|RemoteSessionsTests"` — Expected: FAIL (project missing).
- [ ] **Step 3: Implement** the project, connector, fs (`SftpClient` async APIs where present; streams via `OpenRead`/`Create`), sessions.
- [ ] **Step 4: Run** filter + whole suite — Expected: PASS. Then `BINDER_TEST_SFTP=1 dotnet test --filter SftpIntegrationTests` — Expected: PASS (needs Docker running; if Docker isn't running, report that and leave it for Task 10).
- [ ] **Step 5: Commit** `Binder.Remote: SFTP over SSH.NET`.

### Task 7: App plumbing — the gate, prompts, reading and the sidebar

**Files:**
- Create: `src/Binder/Remote/RemoteGate.cs`, `src/Binder/Remote/RemotePrompts.cs`
- Modify: `src/Binder/Binder.csproj` (reference Binder.Remote), `src/Binder/App.xaml.cs`, `src/Binder.Core/Sidebar/SidebarModel.cs`, `src/Binder/MainWindow.*` where locations are read, titled, listed in the sidebar and the path bar is built, `src/Binder/Operations/Dialogs.cs`
- Test: `tests/Binder.Core.Tests/SidebarTests.cs` (add)

**Interfaces:**
- Consumes: Tasks 1–6.
- Produces: `internal static class RemoteGate` — `bool On` (mirrors settings), `RemoteSessions Sessions` (created on first use only; `[MethodImpl(MethodImplOptions.NoInlining)]` on every member that touches `Binder.Remote` types, and no field of a `Binder.Remote` type outside `RemoteGate`), `Task TurnOffAsync()` (close all, drop sessions), `Task<IRemoteFs> OpenAsync(RemoteLocation, CancellationToken)`.
  `RemotePrompts : IRemotePrompts` shows `Modal`s on the window that started the connect (on its UI thread): `Dialogs.TrustHostAsync` (host, key type, fingerprint; buttons Trust / Cancel), `Dialogs.HostChangedAsync` (danger modal: "The identity of host has changed… someone could be intercepting the connection… if the server was reinstalled, run `ssh-keygen -R host` and connect again"; only Close), `Dialogs.AskSecretAsync` (PasswordBox or TextBox by echo; OK / Cancel).
  `SidebarModel.Build` takes `IReadOnlyList<ServerEntry>? servers` (null = off): a "Servers" section after Network listing each by Name with `SidebarIcon.Server` (new icon value) and path `sftp://…`.
- Behaviour: `LocationReader.Remote` set only while on (calls `RemoteGate`, holds the server while a window shows it); typing/opening `sftp://…` while off shows the "Servers are turned off" status page with a button opening Settings > Servers; path bar segments for remote paths (`me@host` › `home` › `me`); window title via `Location.Title`; F5 re-reads; read errors show the existing failed-read status with Try Again. Clicking a server in the sidebar opens `StartPath` when set, else connects and opens `HomePath`. Sidebar right-click on a server: Open in New Window, Edit…, Disconnect, Remove. Context menu and commands that need local files (Quick Actions, Tags, Compress, Properties, Open in Terminal, Show in Explorer, Quick Look, preview pane, search box) are hidden or disabled for remote rows/folders (`CurrentKind == LocationKind.Remote`).

- [ ] **Step 1: Write failing tests** `Sidebar_ShowsServers_OnlyWhenOn` (null → no section; two servers → section "Servers" with their names and `sftp://` paths).
- [ ] **Step 2: Run** `--filter SidebarTests` — Expected: FAIL.
- [ ] **Step 3: Implement** the sidebar change, gate, prompts, dialogs and window plumbing.
- [ ] **Step 4: Run** the whole suite; build the app (`dotnet build src/Binder -c Debug -p:Platform=x64`) — Expected: PASS, build succeeded. With a test instance whose settings have `ServersEnabled: false` and argument `sftp://x@127.0.0.1/` — Expected: the off status page (check via UI Automation text).
- [ ] **Step 5: Commit** `Servers in the sidebar and address bar`.

### Task 8: Settings > Servers

**Files:**
- Modify: `src/Binder/MainWindow.Settings.cs` (new pane "servers", search keywords `servers ssh sftp scp remote host key`)
- Create: `src/Binder/Remote/ServerEditor.cs` (the Add/Edit `Modal`)

**Interfaces:**
- Consumes: `ServerEntry`, `BinderSettings.Servers/ServersEnabled`, `RemoteGate`.
- Behaviour: switch "Use servers" (description: "Browse and copy files on SSH servers (SFTP). When off, Binder loads no SSH code and makes no connections."). Turning it off with a remote operation running asks first (danger modal: "Stop the transfer and turn off Servers?"); then `RemoteGate.TurnOffAsync`, windows showing a remote place navigate to their start folder, sidebars rebuild, `MenubarChanged()`. List of servers (Name, `user@host:port`) with Add…, Edit…, Remove (Remove also disconnects). Editor fields: Name, Host, Port (default 22), User (placeholder = Windows user name), Key file (optional, Browse… with a file picker starting in `~/.ssh`), Start folder (optional). Validation: host required, port 1–65535, name defaults to host. "Test Connection" connects with the editor's values; its trust/passphrase/password prompts render **inside the editor modal** (an inline panel), not as a second modal; shows "Connected — /home/me" or the error.

- [ ] **Step 1:** Implement the pane and editor.
- [ ] **Step 2:** Build — Expected: succeeded. Test instance with `BINDER_TEST_DIALOG=servers` (add this value: opens Settings at the Servers pane) — Expected via UI Automation: switch, Add… button, and saved servers are present; with servers off no `Binder.Remote` assembly loaded (Task 10 check).
- [ ] **Step 3: Commit** `Settings > Servers`.

### Task 9: Operations on servers

**Files:**
- Modify: `src/Binder/Operations/OperationsController.cs`, `src/Binder/MainWindow.Commands.cs`, `src/Binder/MainWindow.DragDrop.cs`, `src/Binder/MainWindow.ContextMenu.cs`, `src/Binder/MainWindow.Rename.cs`, `src/Binder/MainWindow.FileList.cs` (Open), `src/Binder.Core/Operations/FileClipboard.cs`
- Test: `tests/Binder.Core.Tests/Remote/RemoteClipboardTests.cs`, `tests/Binder.Core.Tests/DropRulesTests.cs` (add)

**Interfaces:**
- Consumes: `RemoteTransfer`, `RemoteActions`, `RemoteGate`, `ShellFileOperation.DeleteAsync`.
- Produces: `FileClipboard` keeps an in-process list when any copied path is `sftp://` (`SetFiles` stores them internally and clears the Windows clipboard of files; `GetFiles` returns the internal list when it is newer than the last Windows clipboard change — use `GetClipboardSequenceNumber`). `DropRules.ChooseKind`: remote → local or local → remote defaults to Copy (Shift = Move); same server defaults to Move.
- Behaviour:
  - `CopyOrMoveAsync`: if any source or the destination is remote → `RemoteTransfer.RunAsync` inside the existing `RunAsync` (verb, subject, route as now, `watch: true`, measure local sources only), then `ShellFileOperation.DeleteAsync(LocalSourcesToRecycle, permanent: false, …)` and `Report` both results. No undo entry.
  - Delete in a remote folder: always permanent; `Dialogs.ConfirmRemoteDeleteAsync(count, firstName, host)` danger modal "Delete N items from host? This can't be undone." (Shift+Delete the same), then `RemoteActions.DeleteAsync`.
  - Rename and New Folder in a remote folder through `RemoteActions`; New Text Document hidden there.
  - Drops onto a remote folder from Binder or Explorer (StorageItems → local paths) run the transfer. Dragging remote rows can only drop inside Binder (the drag offers `InternalFormat` only, no StorageItems).
  - Open on a remote file: download into `%TEMP%\Binder\Remote\<8 random chars>\name` (through `RemoteTransfer`, so it's an operation with progress), set read-only, then open with the shell. Folders navigate.
  - `RefreshAndSelectAsync`/`FoldersChanged` work with `sftp://` folder strings (compare ordinally for remote).

- [ ] **Step 1: Write failing tests** `RemotePaths_StayInBinder_NotOnTheWindowsClipboard`, `WindowsClipboardChange_WinsOverAnOlderRemoteCopy`, `Drop_RemoteToLocal_Copies_ShiftMoves`, `Drop_SameServer_Moves`.
- [ ] **Step 2: Run** `--filter "RemoteClipboardTests|DropRulesTests"` — Expected: FAIL.
- [ ] **Step 3: Implement** the clipboard/drop rules and the app wiring above.
- [ ] **Step 4: Run** whole suite; build the app — Expected: PASS / succeeded.
- [ ] **Step 5: Commit** `Copy, move, rename and delete on servers`.

### Task 10: End-to-end check and docs

**Files:**
- Modify: `AGENTS.md` (new "Servers (SFTP)" section: switch and gate rule, SFTP-only and version floor, known_hosts behaviour, name-safety rule, the IFileOperation exception, no secrets stored, how to test with Docker), `src/Binder/App.xaml.cs` (test hook `BINDER_TEST_ASSEMBLIES=<file>`: 5 s after the first window shows, write loaded assembly names there)

- [ ] **Step 1:** Test instance with servers **off**, argument a local folder, `BINDER_TEST_ASSEMBLIES` set — Expected: file lists neither `Binder.Remote` nor `Renci.SshNet`.
- [ ] **Step 2:** Start the Docker SFTP container (as Task 6), test instance with servers **on**, a saved server for it and a temp `BINDER_TEST_KNOWN_HOSTS` with its key already trusted; open `sftp://tester@127.0.0.1:2222/upload` — Expected via UI Automation: rows listed. Copy a local 20 MB file into it through `BINDER_TEST_DIALOG`-free automation (Ctrl+C/Ctrl+V only with the user's approval for input; otherwise invoke `operations.CopyOrMoveAsync` through a new `BINDER_TEST_DIALOG=remotecopy` hook that copies `BINDER_TEST_FILE` to `BINDER_TEST_DEST`) — Expected: file present on the server with the same size; operation row says "Copied".
- [ ] **Step 3:** In the same run, turn Servers off via settings hook while showing the server — Expected: window goes to its start folder, sidebar has no Servers section.
- [ ] **Step 4:** Stop the test instance and remove only the container this task started; full suite — Expected: PASS.
- [ ] **Step 5: Commit** `Servers: end-to-end checks and AGENTS.md`.
