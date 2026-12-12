# Proposal

## Why

The page "Connect MCP clients" covers Claude Code, Claude Desktop, VS Code and OpenCode in WSL as four unrelated
cards. GitHub Copilot CLI and OpenCode on Windows are missing, OpenCode 2.x (servers under `mcp` → `servers`) is not
known, and there is no setup prompt that a user can paste into the AI assistant.

All MCP servers of the family get the same client page. AzDO MCP went first (its change `unify-client-setup`, AzDO-mcp
pull request 7) and is the binding template: texts, status, prompt rules and behaviour are taken over one to one; only
the product name, server name, program path, secrets and test questions are those of this server.

## What changes

- **Three tool cards** – Claude, GitHub Copilot, OpenCode – each with a toggle between its command-line and desktop
  variant: "Claude Code | Claude Desktop", "Copilot CLI | VS Code", "OpenCode | OpenCode Desktop". The card starts on
  the command-line side and shows one side at a time; each half of the toggle carries a status dot.
- **GitHub Copilot CLI** (new): entry in `%USERPROFILE%\.copilot\mcp-config.json` under `mcpServers`, command
  `copilot mcp add polarion -- "<exe>" --stdio`, detection, setup prompt.
- **OpenCode on Windows** (new), format 1.x and 2.x: the Manager writes into the level the existing file uses (`mcp` or
  `mcp` → `servers`), never moves other servers and shows the detected format; "check" only when the entry is on both
  levels.
- **OpenCode in WSL**: switch "Windows | WSL" on the OpenCode side; entry with the `/mnt/c/…` path and a prompt. The
  Manager does not write into WSL.
- **OpenCode Desktop**: no configuration of its own; the side shows the status of OpenCode and a hint.
- **Setup prompt per client** (new): folded, "Show prompt" / "Hide prompt"; "Copy prompt" works while folded.
- **Test question per side** (new).
- **Claude Code**: "Run" runs the command when the `claude` CLI is found; the status is read from `~/.claude.json`.
- **VS Code**: "User mcp.json" or "Workspace .vscode/mcp.json …".
- **Writing files**: comments and formatting of the client file stay; the backup is named
  `<file>.polarion-mcp-backup-<yyyyMMddHHmmss>` instead of `<file>.bak`, so a second write keeps the first backup.
- **Removed from the page**, as in the template: the button "Remove entry" and the state "active". The Overview keeps
  showing "active" for clients with a running server.

## Capabilities

### Modified Capabilities

- `client-setup`: supported clients, Claude Code "Run", Copilot CLI, OpenCode formats and WSL, setup prompts, test
  question, backup name; "Remove" and the state "active" are dropped.
- `manager-app`: layout of the page "MCP clients"; the Overview lists all clients with their state.

## Impact

- `PolarionMcp.Manager.Core`: `Services/ClientSetup.cs`, a JSONC editor taken over from AzDO MCP, `IShell` (message and
  folder dialogs), `ClientsViewModel.cs`, `OverviewViewModel.cs`.
- `PolarionMcp.Manager`: `Views/ClientsView.xaml`, `Views/OverviewView.xaml`, `Platform/WindowsPlatform.cs`,
  `App.xaml.cs`. The first-start wizard shows the same page in its step "MCP clients".
- Tests, manual chapters 8 and 10, client lists in README and manual, screenshots.
- No new packages, no change to the server, the tools or the write features.

## Out of scope

- Removing entries from client files.
- Running `copilot mcp add` from the Manager: the command is copied or the file is written directly.
- Writing into the WSL file system.
- A "default project" setting (see design D7).
