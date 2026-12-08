# 7. MCP clients

An MCP client starts `polarion-mcp.exe --stdio` itself and talks to it through stdin and stdout. Use
the full path of the program; in the examples it is
`C:\Users\max.muster\AppData\Local\PolarionMcp\bin\polarion-mcp.exe`.

Each client starts its own server process. All of them use the same connections, permissions and
activity log.

## Claude Code

```powershell
claude mcp add --scope user polarion -- "$env:LOCALAPPDATA\PolarionMcp\bin\polarion-mcp.exe" --stdio
claude mcp list
```

## Claude Desktop

Add the server to `%APPDATA%\Claude\claude_desktop_config.json` and restart Claude Desktop:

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

Add the server to the user or workspace file `mcp.json`:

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

## OpenCode

Add the server to `opencode.json`:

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

Follows with the tray Manager (Change 4).
