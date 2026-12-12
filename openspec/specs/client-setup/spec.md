# client-setup Specification

## Purpose
Registering `polarion-mcp.exe` in MCP clients from the Manager, with the program path only and never
a token.

## Requirements

### Requirement: Client states

The view "MCP clients" SHALL show Claude Code, Claude Desktop, VS Code / Copilot and OpenCode (WSL),
each as "active" (a server instance of that client is registered), "set up" (its configuration names
`polarion-mcp.exe`) or "not set up".

#### Scenario: Claude Desktop configured

- **WHEN** `%APPDATA%\Claude\claude_desktop_config.json` has a server whose command is the Manager's
  `polarion-mcp.exe`
- **THEN** Claude Desktop shows "set up"

### Requirement: Write to a client configuration

For Claude Desktop and VS Code, "Write to config" SHALL add a server named `polarion` with the full
path of `polarion-mcp.exe` and the argument `--stdio` to the user's configuration file. It SHALL
keep every other entry, keep a backup of the previous file next to it, and refuse to change a file
that is not valid JSON.

#### Scenario: Existing servers kept

- **WHEN** the configuration already holds other MCP servers
- **THEN** after "Write to config" they are unchanged, `polarion` is added, and a backup of the old
  file exists

#### Scenario: Broken file

- **WHEN** the configuration file is not valid JSON
- **THEN** the Manager changes nothing and says "The configuration file is not valid JSON – nothing
  changed"

### Requirement: Copy for clients without a file to write

For Claude Code the view SHALL offer "Copy command" with the `claude mcp add` command, and for
OpenCode (WSL) "Copy" with the JSON snippet whose path is translated to `/mnt/c/...`. "Remove" SHALL
remove only the `polarion` entry it wrote.

#### Scenario: WSL path

- **WHEN** `polarion-mcp.exe` is in `C:\Users\max.muster\AppData\Local\PolarionMcp\`
- **THEN** the OpenCode snippet names `/mnt/c/Users/max.muster/AppData/Local/PolarionMcp/.../polarion-mcp.exe`

### Requirement: No token in client configurations

No client configuration, copied command or snippet SHALL contain a token or any other secret.

#### Scenario: Written configuration

- **WHEN** the Manager wrote the configuration of every client
- **THEN** none of the files contains a stored token
