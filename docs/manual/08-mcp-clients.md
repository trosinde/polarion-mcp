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

## Claude Code

```powershell
claude mcp add --scope user polarion -- "$env:LOCALAPPDATA\PolarionMcp\current\polarion-mcp.exe" --stdio
claude mcp list
```

`--scope user` makes the server available in all your projects. `claude mcp list` shows `polarion`
and whether Claude Code could start it. Start a new Claude Code session afterwards; inside a session,
`/mcp` lists the servers and their tools.

## Claude Desktop

Claude Desktop reads its servers from `%APPDATA%\Claude\claude_desktop_config.json`. Open the file
(create it if it does not exist), add the server, and quit and restart Claude Desktop – closing the
window is not enough, it keeps running in the tray:

```json
{
  "mcpServers": {
    "polarion": {
      "command": "C:\\Users\\max.muster\\AppData\\Local\\PolarionMcp\\bin\\polarion-mcp.exe",
      "args": ["--stdio"]
    }
  }
}
```

## VS Code with Copilot

VS Code reads MCP servers from `mcp.json`: for all workspaces from your user profile (command
palette: "MCP: Open User Configuration"), or for one workspace from `.vscode\mcp.json`. Add the
server:

```json
{
  "servers": {
    "polarion": {
      "type": "stdio",
      "command": "C:\\Users\\max.muster\\AppData\\Local\\PolarionMcp\\bin\\polarion-mcp.exe",
      "args": ["--stdio"]
    }
  }
}
```

Then start the server from the command palette with "MCP: List Servers", and use Copilot Chat in
agent mode: the Polarion tools appear in its tool list.

## OpenCode

OpenCode reads MCP servers from `opencode.json`, in your project or in your user configuration
folder. Add the server:

```json
{
  "mcp": {
    "polarion": {
      "type": "local",
      "command": ["C:\\Users\\max.muster\\AppData\\Local\\PolarionMcp\\bin\\polarion-mcp.exe", "--stdio"]
    }
  }
}
```

## What the AI learns at the start

The server sends instructions with the connections, the projects and their requirement types, and
how to read in stages. The AI can then use a project ID such as `PROJ-X` directly.

The client configuration never contains a token.

## Automatic setup

"MCP clients" in the Manager shows each client with its state. For Claude Desktop and VS Code,
"Write to configuration" adds the entry `polarion` to the client's file and keeps the old file as
`.bak`; other servers in the file stay. A file that is not valid JSON is left unchanged. For Claude
Code and OpenCode in WSL, "Copy" puts the command or the JSON on the clipboard.

![MCP clients: Claude Code, Claude Desktop (set up), VS Code and OpenCode with their entries](images/manager-clients.png)

Restart the client after writing its configuration.
