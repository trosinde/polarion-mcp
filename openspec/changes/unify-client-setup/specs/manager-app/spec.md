## MODIFIED Requirements

### Requirement: Overview

The view "Overview" SHALL show: whether server instances run, the connections with token status and
projects, tool calls and requirements read today, errors of the last 24 hours with the latest one,
open approvals, and the MCP clients Claude Code, Claude Desktop, GitHub Copilot CLI, VS Code / Copilot
and OpenCode, each as "active" (a server instance of that client is registered), "set up" or "not set
up". "Pause" SHALL pause all instances and "Resume" SHALL resume them.

#### Scenario: Pause

- **WHEN** the user chooses "Pause" and a client calls a tool
- **THEN** the call fails with "Paused by the user" and the Overview shows the instances as paused

#### Scenario: Active client

- **WHEN** a server instance started by Claude Code is registered
- **THEN** the Overview shows Claude Code as "active"

## ADDED Requirements

### Requirement: MCP clients page

The page SHALL show "Connect MCP clients", the note that each client starts `polarion-mcp.exe --stdio` itself and tokens stay in the user profile, the program path with the note that it stays the same after updates and "Copy path", and one card per tool: Claude, GitHub Copilot, OpenCode. The step "MCP clients" of the first-start wizard SHALL show the same page.

#### Scenario: Path shown
- **WHEN** the app runs from the installed location
- **THEN** the path `%LOCALAPPDATA%\PolarionMcp\current\polarion-mcp.exe` is shown with a copy button

#### Scenario: Portable version
- **WHEN** the app runs from an unpacked portable ZIP
- **THEN** the note says that the path changes when the folder is moved

#### Scenario: Copy prompt
- **WHEN** the user clicks "Copy prompt" on the OpenCode side while the prompt is folded
- **THEN** the full OpenCode setup prompt is on the clipboard

### Requirement: CLI and Desktop toggle

Each tool card SHALL have a toggle between its command-line and desktop side ("Claude Code | Claude Desktop", "Copilot CLI | VS Code", "OpenCode | OpenCode Desktop") with a status dot on each side. It SHALL start on the command-line side and show one side at a time.

#### Scenario: Toggle side
- **WHEN** the user clicks "Claude Desktop" on the Claude card
- **THEN** the card shows the Claude Desktop side with its status, entry and prompt

### Requirement: Content of a side

A side SHALL show its name, "CLI" or "Desktop", the status "set up"/"not set up"/"check", the location, the entry, the actions, the section "Setup prompt" with its target, "Show prompt"/"Hide prompt" and "Copy prompt", and the test question. The prompt text SHALL be folded by default.

#### Scenario: Unfold prompt
- **WHEN** the user clicks "Show prompt"
- **THEN** the prompt text is shown and the button reads "Hide prompt"
