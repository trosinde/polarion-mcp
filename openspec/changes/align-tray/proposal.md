# Proposal

## Why

All MCP servers of the family (AzDO, SonarQube, Dependency-Track, Polarion, ServiceNow, Outlook, Intranet) shall have
the same tray icon and tray menu. SonarQube MCP and Dependency-Track MCP set the form; AzDO MCP follows with its change
`align-tray` (AzDO-mcp pull request 8). Polarion MCP has the entries, but builds the menu as a plain WPF context menu
through `H.NotifyIcon.Wpf`: a left click opens the main window instead of the menu, connection lines are disabled
text, "Show open approval (n)" appears only while n > 0, "Stop all server instances" asks the servers to exit and has
no counterpart, the red icon (`app-error.ico`) is never set, no token reminder appears, and update check and version
sit in the menu instead of the footer. The UI proposal in `docs/konzept/ui-proposal/Tray.dc.html` already shows the
family menu.

## What changes

- **Icon** drawn in code, four states: running, attention (yellow dot: approval waiting or token expiring), error (red
  dot: token expired or connection not usable), stopped (grey tile with pause bars). Dot top right with a white ring.
- **Clicks**: left or right click opens the menu, double-click opens the main window.
- **Menu window** like AzDO and SonarQube: header "Polarion MCP Manager" with status dot and "Server running · N clients
  active", one clickable line per connection (dot, short name, token hint) that opens "Connections & tokens" with it
  selected, "Open manager", "Open approvals (N)" (always), "Stop all server instances" ↔ "Resume all server instances"
  (pause, as on the Overview), "Start with Windows", "Exit". Colours from the theme (light and dark).
- **Tooltip** "Polarion MCP Manager – <status>" or "… – Open approvals (N)".
- **Token reminder**: a balloon once per day and connection when its token expires within the reminder days or has
  expired; a click opens "Connections & tokens".
- **Updates**: "Check for updates" and "Version" leave the menu; the footer of the main window shows
  "v<version> · <update state>" as a link.
- `H.NotifyIcon.Wpf` is removed; the WinForms `NotifyIcon` of .NET is used as in the other servers.

## Impact

- `src/PolarionMcp.Manager` (new `Tray/`, `App.xaml.cs`, `MainWindow.xaml`, project file), `TrayViewModel`,
  `MainViewModel` (footer, `ShowConnection`), `Directory.Packages.props`.
- Spec `manager-app` (still in the open change `add-tray-manager`): this change modifies its "Tray menu" requirement;
  archive `add-tray-manager` first.
