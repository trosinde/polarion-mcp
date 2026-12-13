## Why

The server and its command line work, but everything around them needs a terminal and hand-edited
JSON: connections, project visibility and permissions. Approvals do not work at all: without the
Manager, every call whose permission is Ask is refused with "Polarion MCP Manager not running –
approval not possible". Change 4 of phase 1 delivers the Windows tray app that the concept and the
UI proposal (`docs/konzept/ui-proposal/`) describe.

## What Changes

- New project `src/PolarionMcp.Manager` (net10.0-windows, WPF): `PolarionMcp.Manager.exe`, one
  instance per Windows user, with a tray icon and a main window. The pipe host in
  `PolarionMcp.Manager.Core` already exists; the Manager starts it.
- **Tray menu**: state of the connections, active clients and open approvals; "Open manager",
  "Show open approval (n)", "Stop all server instances", "Start with Windows", "Exit".
- **Approval window** for calls in mode Ask: client, tool, connection, project, why it is asked, the
  summary sent by the server, a countdown to the automatic denial, "Allow" and "Deny". Several
  requests queue up.
- **Main window** with six views, as in the UI proposal:
  1. **Overview**: server state, connections, calls and errors today, open approvals, clients;
     "Pause" and "Resume" for all instances.
  2. **Connections & tokens**: add, test, replace the token, remove; detected features; token expiry
     with traffic-light colours.
  3. **Projects & fields**: readable projects with a visibility switch, requirement types (automatic
     or manual), work item types, fields and link roles read live from Polarion.
  4. **Tools & permissions**: group → tool → connection → project with Allowed / Ask / Blocked,
     inherited values shown faded, the effective mode.
  5. **MCP clients**: Claude Code (copy command), Claude Desktop and VS Code (write to the
     client's configuration with a backup), OpenCode in WSL (copy JSON); state per client.
  6. **Log**: activity log with filters for period, client, project and result; CSV export; open
     the folder.
- **First start**: no separate setup window; the connection is set up in "Connections & tokens", the
  projects in "Projects & fields".
- **Start with Windows**: per-user entry under `HKCU\...\Run`, switchable in the tray menu.
- Light and dark mode follow Windows.
- Manual: chapter "Approvals" is written; the chapters on connections, projects, permissions,
  MCP clients and the activity log get their "With the tray Manager" sections, with screenshots
  from the real app.

Scope: exactly what the server can do today, so that it can be tried without the command line. No
writing to Polarion: the phase 2 elements of the UI proposal (write switch, write group, field
changes in the approval window) and the postponed history are left out of the UI, not shown
disabled. Updates, installer and signing are Change 5.

- **Try it early**: until the installer exists, every CI build on Windows uploads a portable ZIP
  (Manager and server, unsigned) as a build artifact, so the owner can try the Manager without
  building it.

## Capabilities

### New Capabilities

- `manager-app`: the tray app – single instance, tray menu, main window views, first start,
  autostart, what it reads and writes.
- `client-setup`: registering `polarion-mcp.exe` in MCP clients without a token, with backups.

### Modified Capabilities

- `approval-flow`: adds the approval window (what it shows, countdown, queue, decision) on the
  Manager side.
- `user-documentation`: the Manager parts of the manual are written, with screenshots of the real
  app.

## Impact

- New `src/PolarionMcp.Manager` (WPF). One package there: `H.NotifyIcon.Wpf` (MIT, named in the
  concept) for the tray icon. No new package in `PolarionMcp.Core`, `PolarionMcp.Server` or
  `PolarionMcp.Manager.Core`.
- `PolarionMcp.Manager.Core` gains the view models and services (no WPF types), tested on Linux in
  `tests/PolarionMcp.Tests`.
- The connection test of `connection add|test|set-token` moves from `PolarionMcp.Server` into
  `PolarionMcp.Core`, so the command line and the Manager share it; no behaviour change.
- CI: the Windows job builds the Manager and runs its UI smoke tests; the solution still builds on
  Linux with Windows targeting enabled.
- Writes only in the user profile: `%LOCALAPPDATA%\PolarionMcpData\`, the clients' own
  configuration files under `%APPDATA%` / `%USERPROFILE%`, and `HKCU`.
