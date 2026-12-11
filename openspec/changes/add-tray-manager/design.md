## Context

See proposal.md for the motivation. What exists:

- `PolarionMcp.Manager.Core.Ipc.ManagerHost`: the pipe host with instance list, approval queue,
  `RespondAsync`, `PauseAsync`, `ResumeAsync`, `RequestServersExitAsync`, `ReloadAsync` and the events
  `Changed`, `ApprovalRequested`, `ApprovalClosed`, `ShowRequested` (pipe message `show`). Its events
  come on worker threads.
- `PolarionMcp.Core`: `ConnectionStore` (add, set token, remove, update), `PermissionStore`
  (get, save), `AuditLog` (read, filter, CSV export), `SettingsStore`, detection and type detection.
  Running servers already watch the files and reload.
- The connection test with its report lives in `PolarionMcp.Server/ConnectionCommand.cs` (internal).
- The container used for development is Linux: WPF builds there with Windows targeting, but runs only
  on Windows. The owner tries the app on Windows.

## Goals / Non-Goals

**Goals:**
- Everything the command line can do today, plus approvals, in a user interface.
- View logic testable on Linux without WPF.
- The owner can try every CI build without building it.

**Non-Goals:**
- Writing to Polarion, the write switch, history (phase 2 / postponed): not shown at all.
- Installer, updates, signing, autostart through an installer (Change 5).
- Pixel-exact copy of the UI proposal; it is the reference for layout, texts and colours.

## Decisions

### Two layers: Manager.Core without WPF, Manager with WPF

`PolarionMcp.Manager.Core` (net10.0) holds one view model per view, the approval queue model, the
client-setup service, the autostart abstraction and the app state. View models implement
`INotifyPropertyChanged` with a small base class and a small `ICommand` implementation of our own,
so Manager.Core needs no package. A `IUiDispatcher` interface moves `ManagerHost` events to the UI
thread; tests use an inline dispatcher.

`PolarionMcp.Manager` (net10.0-windows, WPF, `EnableWindowsTargeting` so the solution still builds
on Linux) holds XAML views, the tray icon (`H.NotifyIcon.Wpf`), the approval window, theme resources
and the Windows implementations (registry, mutex, dispatcher). Alternative: CommunityToolkit.Mvvm in
Manager.Core – rejected, it would add a package there for a few lines of code.

### Shared connection service

The add / test / set-token flow (detect, refuse on 401 or missing REST API, save, detect types,
report) moves into `PolarionMcp.Core` as a connection service that returns a structured report.
`ConnectionCommand` prints the report as today; the Manager binds it. The existing command tests
guard the move. Alternative: the Manager runs `polarion-mcp.exe connection …` as a process – rejected,
it would need the token on stdin of a child process and parse text output.

### Single instance through a mutex and the existing pipe

A named mutex `Local\PolarionMcp.Manager.<user SID>` decides. A second process connects to the
Manager pipe, sends the existing `show` message and exits; the first raises the main window on
`ShowRequested`.

### Approval window

One topmost window bound to the approval queue model. The countdown runs from the time the request
arrived to 2 minutes; the server's own timeout stays authoritative, and `ApprovalClosed` closes or
advances the window when the server withdraws a request. "Why asked" is computed with
`PermissionResolver` from the current `permissions.json` (the level that set Ask).

### Client setup

The service knows four clients with their file locations:
- Claude Desktop: `%APPDATA%\Claude\claude_desktop_config.json`, key `mcpServers`;
- VS Code: `%APPDATA%\Code\User\mcp.json`, key `servers`;
- Claude Code: copy only (`claude mcp add --scope user polarion -- "<path>" --stdio`);
- OpenCode (WSL): copy only, path translated to `/mnt/<drive>/...`.

Writing edits the file as `JsonNode`, adds or replaces only `polarion`, writes a backup
`<file>.bak` first and refuses invalid JSON. "set up" means the file names our `polarion-mcp.exe`;
"active" comes from `ManagerHost.Instances` by client name. The program path is the
`polarion-mcp.exe` next to the Manager.

### Fields read live

"Projects & fields" reads fields with the same Core code as `polarion_list_fields` when the user
opens a type, and shows the source (fields metadata or sample). Nothing is cached beyond the view.

### Theme

Light and dark resource dictionaries; the Manager follows `AppsUseLightTheme` of the current user and
switches when Windows changes it. Traffic-light colours are real red, yellow, green as in the concept.

### Tests

- Linux, `tests/PolarionMcp.Tests`: view models against the in-process fake Polarion and a fake
  `ManagerHost` transport; client-setup service against temporary files; connection service through
  the existing command tests.
- Windows, `tests/PolarionMcp.ManagerTests` (new, net10.0-windows, STA): each view and the approval
  window is created with example data and rendered off-screen (catches XAML and binding errors);
  single instance with two processes; Run key on a test value name.
- Manual screenshots: the same off-screen rendering writes PNGs to `docs/manual/images/` when
  `POLARIONMCP_WRITE_SCREENSHOTS=1`. PNG rendering is not byte-stable across machines, so there is
  no staleness comparison; the documentation tests check that every referenced image exists.

### Portable build artifact

The Windows CI job publishes server and Manager self-contained for win-x64 into one folder and
uploads it as `PolarionMcp-portable-<sha>.zip` (retention 14 days). Self-contained, so the owner
needs no .NET runtime. Unsigned until Change 5.

## Risks / Trade-offs

- [WPF cannot be run in the Linux container] → logic in Manager.Core with Linux tests; render tests
  and the artifact on Windows CI; the owner tries the artifact.
- [Unsigned executables may be blocked by SmartScreen or AppLocker] → documented in the manual's
  troubleshooting; signing comes with Change 5.
- [Clients change their configuration formats] → the service refuses what it does not understand and
  offers "Copy JSON" instead.
- [Manual chapter numbers] → PR #14 renumbers the manual; this change builds on whichever numbering
  is on `main` when it is applied.

## Migration Plan

New app; nothing to migrate. The command line keeps working unchanged.

## Open Questions

- Tray icon artwork: a simple placeholder icon now, final artwork with Change 5.
