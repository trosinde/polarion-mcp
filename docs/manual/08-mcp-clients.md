# 8. MCP clients

You do not start Polarion MCP yourself. The AI client starts `polarion-mcp.exe --stdio` when it
needs it and talks to it through stdin and stdout. You only register the program once per client:
where it is and that it takes `--stdio`.

Use the full path of the program. In the examples it is
`C:\Users\max.muster\AppData\Local\PolarionMcp\current\polarion-mcp.exe`; replace `max.muster` with
your Windows user name, or run `"$env:LOCALAPPDATA\PolarionMcp\current\polarion-mcp.exe"` in PowerShell
to see your path.

Each client starts its own server process. All of them use the same connections, permissions and
activity log. The client configuration never contains a token.

## Check that it works

In every client, the quickest check is to ask the AI whether the connection works. It calls
`polarion_ping`, which is always allowed:

![A chat in which the user asks whether the Polarion connection works; the AI calls polarion_ping and gets state OK with the detected features](images/chat-ping.svg)

*Illustration: real tool call and result against a test server; the AI's wording varies.*

If the AI says it has no Polarion tools, see
[chapter 10](10-troubleshooting.md#the-ai-client-shows-no-polarion-tools).

## Set up from the Manager

"MCP clients" in the Manager adds the server with one click or gives you a prompt with which the
assistant sets itself up. It is the same page as in the other MCP servers of the family.

![Connect MCP clients: the program path, then one card per tool with a CLI | Desktop toggle](images/manager-clients.png)

The entry is the same for all clients:

| Item | Value |
|---|---|
| Server name | `polarion` |
| Program | `%LOCALAPPDATA%\PolarionMcp\current\polarion-mcp.exe` (written out in the entry). For the portable version, the path in the unpacked folder. For OpenCode in WSL, the same path as `/mnt/c/…`. |
| Argument | `--stdio` |

The entry contains no token, no Polarion URL and no project names. At the top of the page, "Program"
shows the path with "Copy path" and the note "The path stays the same after updates. Every change
makes a backup of the client file first."

### One card per tool

Each card has a toggle at the top right between the command-line and the desktop variant; it starts
on the command-line side. A dot on each half of the toggle shows the status of that side.

| Tool | CLI | Desktop |
|---|---|---|
| Claude | Claude Code | Claude Desktop |
| GitHub Copilot | Copilot CLI | VS Code |
| OpenCode | OpenCode | OpenCode Desktop |

A side shows its name, "CLI" or "Desktop", the status, where the entry is written, the entry itself,
the buttons, the section "Setup prompt" and the test question.

| Status | Meaning |
|---|---|
| "set up" | The client has an entry for `polarion-mcp.exe`. For OpenCode with the detected format: "set up · format 1.x" or "set up · format 2.x". |
| "not set up" | No entry yet. |
| "check" (yellow) | OpenCode only: `polarion` is under `mcp` and under `mcp` → `servers` ([chapter 10](10-troubleshooting.md#opencode-entry-on-both-levels)). |
| "File faulty" (red) | The client's file is not valid JSON; the Manager writes nothing into it. |
| "copy to set up" | OpenCode in WSL: the Manager cannot see or write the file in WSL; copy the entry or the prompt. |
| "uses OpenCode config" | OpenCode Desktop: green when OpenCode is set up. |

The Overview lists the five clients with "active" (a server of that client is running), "set up" or
"not set up".

### One-click setup

| Side | Button | What happens |
|---|---|---|
| Claude Code | "Run" | Runs `claude mcp add --scope user polarion -- "<path>\polarion-mcp.exe" --stdio` if the Claude Code CLI is found. |
| Claude Code | "Copy command" | Copies the same command. Run it in a terminal. |
| Claude Desktop | "Write to config" | Adds the server under `mcpServers` in `%APPDATA%\Claude\claude_desktop_config.json`. |
| Copilot CLI | "Write to config" | Adds the server under `mcpServers` in `%USERPROFILE%\.copilot\mcp-config.json`; works without the CLI. |
| Copilot CLI | "Copy command" | Copies `copilot mcp add polarion -- "<path>\polarion-mcp.exe" --stdio`. |
| VS Code | "User mcp.json" | Adds the server under `servers` in `%APPDATA%\Code\User\mcp.json`, for all workspaces. |
| VS Code | "Workspace .vscode/mcp.json …" | Asks for a workspace folder and adds the server to its `.vscode\mcp.json`. |
| OpenCode (Windows) | "Write to config" | Adds the server to `%USERPROFILE%\.config\opencode\opencode.jsonc` (or `opencode.json`): directly under `mcp` for OpenCode 1.x, under `mcp` → `servers` for 2.x – the format the file already uses; a new file gets 1.x. |
| OpenCode (Windows, WSL) | "Copy JSON" | Copies the entry. With "OpenCode runs in: WSL" it uses the `/mnt/c/…` path. |
| OpenCode Desktop | "Copy config path" | OpenCode Desktop has no configuration of its own: it uses the configuration of the OpenCode server it connects to (Windows or WSL). |

When writing a file, the Manager changes only its own entry `polarion`; other servers, settings and
comments stay and are never moved. It first makes a backup next to the file,
`<file>.polarion-mcp-backup-<YYYYMMDDhhmmss>`, then reports "Added" with the file and the backup, or
"Not added" with "The file was not changed." and the reason. An entry is removed in the client
itself, for example with `claude mcp remove --scope user polarion`.

Restart the client after writing its configuration.

### Setup prompt

Each side with an entry has the section "Setup prompt". The text is folded; "Show prompt" unfolds
it, "Hide prompt" folds it again, and "Copy prompt" copies the full text either way. Paste it into
the assistant named on the side ("Paste into Claude Code", "Paste into Copilot CLI", "Paste into
Copilot Chat in agent mode", "Paste into OpenCode"; for Claude Desktop "for an assistant with file
access (e.g. Claude Code)"). The OpenCode prompt first asks for `opencode --version`, because 1.x
and 2.x keep servers on different levels.

All prompts ask the assistant to back up the file first, change nothing else and write valid JSON.
They contain no token, no Polarion URL and no project name, so you can pass them on.

### Test question

After restarting the client, ask the test question shown on each side:

> Which Polarion projects do you know?

When a project is set up, the side also suggests a second question with the first visible project of
the first connection, for example:

> Show the requirement IDs in PROJ-X

## Set up by hand

### Claude Code

```powershell
claude mcp add --scope user polarion -- "$env:LOCALAPPDATA\PolarionMcp\current\polarion-mcp.exe" --stdio
claude mcp list
```

`--scope user` makes the server available in all your projects. `claude mcp list` shows `polarion`
and whether Claude Code could start it. Start a new Claude Code session afterwards; inside a session,
`/mcp` lists the servers and their tools.

### Claude Desktop

Claude Desktop reads its servers from `%APPDATA%\Claude\claude_desktop_config.json`. Open the file
(create it if it does not exist), add the server, and quit and restart Claude Desktop – closing the
window is not enough, it keeps running in the tray:

```json
{
  "mcpServers": {
    "polarion": {
      "command": "C:\\Users\\max.muster\\AppData\\Local\\PolarionMcp\\current\\polarion-mcp.exe",
      "args": ["--stdio"]
    }
  }
}
```

### GitHub Copilot CLI

```powershell
copilot mcp add polarion -- "$env:LOCALAPPDATA\PolarionMcp\current\polarion-mcp.exe" --stdio
copilot mcp list
```

The entry lands in `%USERPROFILE%\.copilot\mcp-config.json` under `mcpServers`.

### VS Code with Copilot

VS Code reads MCP servers from `mcp.json`: for all workspaces from your user profile (command
palette: "MCP: Open User Configuration"), or for one workspace from `.vscode\mcp.json`. Add the
server:

```json
{
  "servers": {
    "polarion": {
      "type": "stdio",
      "command": "C:\\Users\\max.muster\\AppData\\Local\\PolarionMcp\\current\\polarion-mcp.exe",
      "args": ["--stdio"]
    }
  }
}
```

Then start the server from the command palette with "MCP: List Servers", and use Copilot Chat in
agent mode: the Polarion tools appear in its tool list.

### OpenCode

OpenCode reads MCP servers from `opencode.json` or `opencode.jsonc`, in your project or in
`%USERPROFILE%\.config\opencode`. With OpenCode 1.x the server goes directly under `mcp`, as below;
with 2.x under `mcp` → `servers`. Add the server:

```json
{
  "mcp": {
    "polarion": {
      "type": "local",
      "command": ["C:\\Users\\max.muster\\AppData\\Local\\PolarionMcp\\current\\polarion-mcp.exe", "--stdio"]
    }
  }
}
```

## What the AI learns at the start

The server sends instructions with the connections, the projects and their requirement types, and
how to read in stages. The AI can then use a project ID such as `PROJ-X` directly.

The client configuration never contains a token.
