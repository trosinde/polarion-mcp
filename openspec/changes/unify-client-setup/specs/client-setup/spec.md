## RENAMED Requirements

- FROM: `### Requirement: Client states`
- TO: `### Requirement: Supported clients`
- FROM: `### Requirement: Write to a client configuration`
- TO: `### Requirement: File-based clients`

## MODIFIED Requirements

### Requirement: Supported clients

The Manager SHALL support three tools, each with a command-line and a desktop variant: Claude (Claude Code, Claude Desktop), GitHub Copilot (Copilot CLI, VS Code) and OpenCode (OpenCode, OpenCode Desktop). For Claude Code, Claude Desktop, Copilot CLI, VS Code and OpenCode it SHALL detect whether a `polarion` entry pointing to `polarion-mcp` exists and show "set up" or "not set up".

#### Scenario: Claude Desktop configured
- **WHEN** `claude_desktop_config.json` contains a server entry pointing to `polarion-mcp.exe`
- **THEN** Claude Desktop shows "set up"

#### Scenario: Copilot CLI detected
- **WHEN** `%USERPROFILE%\.copilot\mcp-config.json` contains `mcpServers` → `polarion` pointing to `polarion-mcp.exe`
- **THEN** Copilot CLI shows "set up"

### Requirement: File-based clients

For Claude Desktop (`%APPDATA%\Claude\claude_desktop_config.json`), Copilot CLI (`%USERPROFILE%\.copilot\mcp-config.json`), OpenCode (`%USERPROFILE%\.config\opencode\opencode.jsonc` or `opencode.json`) and VS Code (user `%APPDATA%\Code\User\mcp.json` or workspace `.vscode\mcp.json`) the Manager SHALL add or update only its own entry and keep all other content.

#### Scenario: Existing servers kept
- **WHEN** the Claude Desktop config already lists other MCP servers
- **THEN** after writing they are unchanged and `polarion` is added

#### Scenario: JSONC comments kept
- **WHEN** `opencode.jsonc` contains comments
- **THEN** the comments are still present after writing

#### Scenario: Broken file
- **WHEN** the client file is not valid JSON
- **THEN** the Manager changes nothing, reports "Not added" with “The file was not changed.” and the parse error, and the side shows "File faulty"

### Requirement: No token in client configurations

Every entry, copied command and snippet SHALL use the server name `polarion`, the full path of `polarion-mcp.exe` (installed: `%LOCALAPPDATA%\PolarionMcp\current\polarion-mcp.exe`, expanded) and the argument `--stdio`, and SHALL contain no token, no Polarion URL and no other secret.

#### Scenario: Written configuration
- **WHEN** the Manager wrote the configuration of every client
- **THEN** none of the files contains a stored token or a Polarion URL

## ADDED Requirements

### Requirement: Claude Code

For Claude Code the Manager SHALL offer "Copy command" (`claude mcp add --scope user polarion -- "<exe>" --stdio`) and "Run", which runs the command if the `claude` CLI is found.

#### Scenario: CLI missing
- **WHEN** "Run" is clicked and `claude` is not on PATH
- **THEN** the Manager says “Claude Code CLI (“claude”) not found. Copy the command and run it in a terminal.” and the command stays copyable

### Requirement: Backup before writing

Before changing a client file the Manager SHALL save a copy next to it named `<file>.polarion-mcp-backup-<yyyyMMddHHmmss>`.

#### Scenario: Backup created
- **WHEN** an entry is written to an existing file
- **THEN** a backup with the original content exists

### Requirement: GitHub Copilot CLI

For Copilot CLI the Manager SHALL offer "Write to config", which writes `{"type":"local","command":"<exe>","args":["--stdio"],"tools":["*"]}` under `mcpServers` → `polarion` in `%USERPROFILE%\.copilot\mcp-config.json`, and "Copy command" (`copilot mcp add polarion -- "<exe>" --stdio`). When `copilot` is not on PATH the side SHALL say so; writing the file SHALL still work.

#### Scenario: Write without the CLI
- **WHEN** `copilot` is not on PATH and "Write to config" is clicked
- **THEN** the entry is written and the hint “Copilot CLI (“copilot”) not found on PATH – copy the command or write the file.” is shown

### Requirement: OpenCode configuration format

The Manager SHALL detect the OpenCode format from the existing file (2.x when `mcp` holds an object `servers`, otherwise 1.x), write the entry `{"type":"local","command":["<exe>","--stdio"],"enabled":true}` on that level (1.x: `mcp` → `polarion`, 2.x: `mcp` → `servers` → `polarion`), never move other servers, and show "set up · format 1.x" or "set up · format 2.x".

#### Scenario: New file
- **WHEN** no OpenCode configuration exists and "Write to config" is clicked
- **THEN** `polarion` is written directly under `mcp` and the status is "set up · format 1.x"

#### Scenario: 2.x file
- **WHEN** `opencode.json` contains `"mcp": { "servers": { "other": { … } } }` and the entry is written
- **THEN** `polarion` is added under `mcp` → `servers`, `other` is unchanged and the status is "set up · format 2.x"

### Requirement: OpenCode entry on both levels

When the `polarion` entry exists both under `mcp` and under `mcp` → `servers`, the OpenCode side SHALL show "check" (yellow) with the hint ““polarion” is under “mcp” and under “mcp” → “servers” – keep one”.

#### Scenario: Entry on both levels
- **WHEN** `polarion` is under `mcp` and under `mcp` → `servers`
- **THEN** the OpenCode side shows "check" and the hint

### Requirement: OpenCode in WSL

The OpenCode side SHALL offer a switch "Windows | WSL". For WSL it SHALL show the entry with the program path as `/mnt/<drive>/…`, the location `~/.config/opencode/opencode.json (in WSL)`, the status "copy to set up", only the action "Copy JSON", and a WSL setup prompt; the Manager SHALL NOT write into WSL.

#### Scenario: WSL path
- **WHEN** the program path is `C:\Users\max.muster\AppData\Local\PolarionMcp\current\polarion-mcp.exe` and WSL is chosen
- **THEN** the entry uses `/mnt/c/Users/max.muster/AppData/Local/PolarionMcp/current/polarion-mcp.exe`

### Requirement: OpenCode Desktop

The OpenCode Desktop side SHALL show no entry and no prompt, but the text “No config of its own: uses the configuration of the OpenCode server it connects to (Windows or WSL).” and the status of the OpenCode side.

#### Scenario: Desktop mirrors the CLI status
- **WHEN** OpenCode is set up
- **THEN** OpenCode Desktop shows "uses OpenCode config" in green

### Requirement: Setup prompt per client

For Claude Code, Claude Desktop, Copilot CLI, VS Code and OpenCode (Windows and WSL) the Manager SHALL provide a setup prompt in English that a user can paste into an AI assistant. It SHALL name the server name `polarion`, the program path and the exact entry or command. A prompt that edits a file SHALL name the client's config location and tell the assistant to back up the file first, keep all other content and write valid JSON.

#### Scenario: Claude Code prompt
- **WHEN** the Claude Code prompt is shown
- **THEN** it asks to run `claude mcp add --scope user polarion -- "<exe>" --stdio` and to check the result with `claude mcp list`

#### Scenario: Copilot CLI prompt
- **WHEN** the Copilot CLI prompt is shown
- **THEN** it asks to run `copilot mcp add polarion -- "<exe>" --stdio`, to replace an existing entry in `~/.copilot/mcp-config.json` and to check the result with `copilot mcp list`

#### Scenario: OpenCode prompt checks the version
- **WHEN** the OpenCode prompt is shown
- **THEN** it asks to run `opencode --version` first, names the entry `"polarion": {"type":"local","command":["<exe>","--stdio"],"enabled":true}`, puts it directly under “mcp” for OpenCode 1.x and under “mcp” → “servers” for 2.x, and tells the assistant not to move other servers between the two levels

#### Scenario: Claude Desktop prompt for an assistant with file access
- **WHEN** the Claude Desktop prompt is shown
- **THEN** it is marked "for an assistant with file access (e.g. Claude Code)" and names `claude_desktop_config.json` with the `mcpServers` entry

### Requirement: Prompt content rules

A setup prompt SHALL contain no token, no Polarion URL and no project name, and SHALL tell the assistant not to add or change tokens.

#### Scenario: No secrets in prompts
- **WHEN** connections with tokens and projects are configured
- **THEN** none of the prompts contains a token, a Polarion URL or a project name

### Requirement: Test question

Each side with a setup prompt SHALL show a test question for after the client restart: “Which Polarion projects do you know?” and, when a visible project is set up, “Show the requirement IDs in <project>” with the ID of the first visible project of the first connection.

#### Scenario: Test question with project
- **WHEN** PROJ-X is the first visible project
- **THEN** the test question includes “Show the requirement IDs in PROJ-X”

#### Scenario: No project yet
- **WHEN** no connection is set up
- **THEN** the test question is only “Which Polarion projects do you know?”

## REMOVED Requirements

### Requirement: Copy for clients without a file to write

**Reason**: Claude Code and OpenCode in WSL have requirements of their own now. "Remove" does not exist in the AzDO MCP Manager, which is the template for the client page.
**Migration**: "Copy command" and "Run" are in "Claude Code", the WSL entry is in "OpenCode in WSL". An entry is removed in the client itself, for example with `claude mcp remove --scope user polarion` or by deleting `polarion` from the client's file.
