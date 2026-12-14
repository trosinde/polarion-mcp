## MODIFIED Requirements

### Requirement: Tray menu

A click on the tray icon SHALL open the tray menu; a double-click SHALL open the main window. The menu SHALL show the
header "Polarion MCP Manager" with a status dot and "Server running · N clients active" (or "Server paused"), one
clickable line per connection with status dot and token hint, then "Open manager", "Open approvals (N)",
"Stop all server instances" (while stopped "Resume all server instances"), "Start with Windows" with check mark and
"Exit". Closing the main window SHALL keep the Manager in the tray; "Exit" SHALL end it.

#### Scenario: Close window

- **WHEN** the user closes the main window
- **THEN** the Manager keeps running in the tray and approvals still work

#### Scenario: Stop and resume

- **WHEN** the user chooses "Stop all server instances" and later "Resume all server instances"
- **THEN** all server instances reject calls while stopped, the icon is grey with pause bars, and calls work again
  after resuming

#### Scenario: Connection entry

- **WHEN** the user clicks the line of connection "POLARION"
- **THEN** the main window opens on "Connections & tokens" with POLARION selected

## ADDED Requirements

### Requirement: Tray icon states

The tray icon SHALL show the Polarion MCP glyph on a blue tile in one of four states: running (no dot), attention
(yellow dot top right: approval open or token within its reminder days), error (red dot top right: token expired or
connection not usable), stopped (grey tile with pause bars). The tooltip SHALL read "Polarion MCP Manager – <status>",
or "Polarion MCP Manager – Open approvals (N)" while approvals are open.

#### Scenario: Approval open

- **WHEN** an approval is open
- **THEN** the icon shows the yellow dot and the tooltip reads "Polarion MCP Manager – Open approvals (1)"

### Requirement: Token reminder

Once per day and connection the Manager SHALL show a tray balloon when the connection's token expires within its
reminder days or has expired. A click on the balloon SHALL open "Connections & tokens".

#### Scenario: Token expires soon

- **WHEN** the token of POLARION expires in 2 days and the reminder days are 14
- **THEN** a balloon "Token for POLARION: expires in 2 days" appears at most once that day

### Requirement: Version and updates in the footer

The footer of the main window SHALL show "v<version> · <update state>" as a link; the tray menu SHALL NOT carry update
or version entries. A click SHALL check for updates, or offer the available update.

#### Scenario: Update available

- **WHEN** an update to 0.4.0 is found
- **THEN** the footer reads "v<version> · Update to 0.4.0 available" and a click offers the update
