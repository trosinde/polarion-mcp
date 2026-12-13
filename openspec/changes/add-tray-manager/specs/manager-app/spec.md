## Purpose

The Windows tray app Polarion MCP Manager: it manages connections, projects and permissions with a
user interface, shows approvals and the activity log, and runs as the normal user.

## ADDED Requirements

### Requirement: One instance per user

`PolarionMcp.Manager.exe` SHALL run at most once per Windows user. Starting it again SHALL bring the
running instance's main window to the front and exit. It SHALL host the approval pipe while it runs.

#### Scenario: Started twice

- **WHEN** the Manager runs and the user starts `PolarionMcp.Manager.exe` again
- **THEN** the main window of the running Manager comes to the front and the second process exits
  with code 0

#### Scenario: Servers register

- **WHEN** the Manager starts while two server instances run
- **THEN** the Overview lists both clients within 10 seconds

### Requirement: Tray menu

The tray icon SHALL show a tooltip with the number of active clients and open approvals, and a menu
with the connection states and the items "Open manager", "Show open approval (n)" (only while n > 0),
"Stop all server instances", "Start with Windows" (a check item) and "Exit". Closing the main window
SHALL keep the Manager in the tray; "Exit" SHALL end it.

#### Scenario: Close window

- **WHEN** the user closes the main window
- **THEN** the Manager keeps running in the tray and approvals still work

#### Scenario: Stop all

- **WHEN** the user chooses "Stop all server instances"
- **THEN** every registered server instance is asked to exit and the Overview shows no active
  client afterwards

### Requirement: Start with Windows

"Start with Windows" SHALL add or remove a value for the Manager under
`HKCU\Software\Microsoft\Windows\CurrentVersion\Run` and SHALL write nowhere else in the registry.

#### Scenario: Switched on

- **WHEN** the user checks "Start with Windows"
- **THEN** the Run key of the current user holds the Manager's path, and the check mark is shown at
  the next start

### Requirement: Overview

The view "Overview" SHALL show: whether server instances run, the connections with token status and
projects, tool calls and requirements read today, errors of the last 24 hours with the latest one,
open approvals, and the MCP clients with their state. "Pause" SHALL pause all instances and "Resume"
SHALL resume them.

#### Scenario: Pause

- **WHEN** the user chooses "Pause" and a client calls a tool
- **THEN** the call fails with "Paused by the user" and the Overview shows the instances as paused

### Requirement: Connections in the Manager

The view "Connections & tokens" SHALL add, test and remove connections and replace tokens with the
same rules and the same test as the command line. The token field SHALL never show a stored token,
and a connection SHALL be saved only after its test passed. The view SHALL show the detected
features and the token expiry with green, yellow or red.

#### Scenario: Add with a wrong token

- **WHEN** the user adds a connection and Polarion refuses the token
- **THEN** the view shows "401 Token expired or invalid" and nothing is saved

#### Scenario: Stored token

- **WHEN** the user opens an existing connection
- **THEN** the token field is empty and labelled "Personal access token (stored encrypted, cannot be
  shown again)"

### Requirement: Projects in the Manager

The view "Projects & fields" SHALL list the readable projects per connection with a visibility
switch, show their work item types, link roles and requirement types (automatic or manual), let the
user set the requirement types or return to the automatic choice, and show the fields of a
requirement type read from Polarion when the user opens them.

#### Scenario: Hide a project

- **WHEN** the user switches a project to not visible
- **THEN** running servers refuse calls for it and leave it out of their instructions, without a
  restart

### Requirement: Permissions in the Manager

The view "Tools & permissions" SHALL edit the modes of `permissions.json` for groups and tools at the
global, connection and project level. It SHALL show inherited modes faded, remove an override on
request, and show the effective mode. The System group SHALL be shown as "always allowed" and not be
editable. Phase 2 groups SHALL be shown disabled.

#### Scenario: Override and reset

- **WHEN** the user sets `polarion_get_requirements` to Ask for `PROJ-X` and later removes the
  override
- **THEN** `permissions.json` first holds the override and afterwards not, and running servers apply
  each state from their next call

### Requirement: Log in the Manager

The view "Log" SHALL show the activity log with filters for the period (today, 7 days, 30 days),
client, project and result, a summary line, "Export CSV" with the current filter, and "Open folder".
It SHALL show metadata only, as stored.

#### Scenario: Filter and export

- **WHEN** the user filters to "Denied / blocked" and exports
- **THEN** the CSV holds only denied and blocked calls

### Requirement: First start

When no connection exists, the Manager SHALL start like with connections: it SHALL NOT open a
separate setup window. The connection is set up in the view "Connections & tokens", the projects in
the view "Projects & fields".

#### Scenario: Nothing set up

- **WHEN** the Manager starts without `--tray` and `connections.json` holds no connection
- **THEN** the main window opens on the overview, no other window opens, and "Connections & tokens"
  shows the form for a new connection

### Requirement: Manager stays in the user profile

The Manager SHALL run without admin rights and SHALL write only to `%LOCALAPPDATA%\PolarionMcpData\`,
to the MCP clients' configuration files of the current user, and to the current user's Run key. It
SHALL never write a token in plain text and never show one.

#### Scenario: Standard account

- **WHEN** the Manager runs on an account without admin rights
- **THEN** every view works and no UAC prompt appears

### Requirement: Portable build to try

Until the installer exists, the Windows CI job SHALL publish a portable ZIP with
`PolarionMcp.Manager.exe` and `polarion-mcp.exe` as a build artifact. Unpacked anywhere in the user
profile, the Manager SHALL start from it and register the `polarion-mcp.exe` next to it in clients.

#### Scenario: Try from the artifact

- **WHEN** the owner downloads the ZIP of a green CI run, unpacks it and starts `PolarionMcp.Manager.exe`
- **THEN** the main window opens, and the client setup uses the path of the unpacked `polarion-mcp.exe`

### Requirement: Main window as in the AzDO MCP Manager

The main window SHALL have the frame of the AzDO MCP Manager: a navigation list on the left with one
icon and one title per page (Overview, Connections & tokens, Projects & fields, Tools & permissions,
MCP clients, Log), the selected entry marked with an accent bar, and the page in a content panel with
its own background, a top and left border and a rounded top-left corner. Selecting a navigation entry
with the mouse or the keyboard SHALL show its page.

#### Scenario: Navigation switches the page

- **WHEN** the user selects "Connections & tokens" in the navigation
- **THEN** the Connections page is shown, the entry is marked, and with no connection set up the form
  for a new connection is ready ("Test and save")

#### Scenario: Page changed in code

- **WHEN** the Manager switches to a page itself, for example from the tray menu
- **THEN** the navigation marks that page's entry

### Requirement: Pages as in the AzDO MCP Manager

Each page SHALL follow the layout of its AzDO MCP Manager counterpart: title with a short line below
and the page actions on the right, content in cards, and footnotes for marked column headers. In
"Tools & permissions" the mode SHALL be a switch Allowed / Ask / Blocked that shows the inherited
mode faded, and a reset button SHALL remove the own value.

#### Scenario: Mode switch

- **WHEN** a tool inherits "Allowed" and the user clicks "Blocked" in its row
- **THEN** the level gets its own value "Blocked", the switch is no longer faded, and the reset
  button appears
