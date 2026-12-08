# 1. Introduction

Polarion MCP connects AI clients with Siemens Polarion. An AI client – Claude Code, Claude Desktop,
OpenCode or VS Code with Copilot – starts the program `polarion-mcp.exe` and talks to it through the
Model Context Protocol (MCP). The server offers tools such as "list the requirement IDs of a
project" or "read these requirements", and calls the Polarion REST API with your token.

## What you control

- **Which servers and projects.** You add the connections; each readable project appears and can be
  hidden.
- **Which tools.** Each tool group, tool, connection and project can be Allowed, Ask or Blocked.
- **What counts as a requirement.** Per project you see and correct which work item types are
  requirement types.
- **What happened.** The activity log records every call with metadata only.

## What it does not do

- It does not write to Polarion. Writing field values is planned for a later phase and will start
  with the permission Ask.
- It keeps no copy of your requirements: no cache, no index. Every answer comes fresh from Polarion.
- It does not pass your token to the AI.

## Parts

| Part | What | Status |
|---|---|---|
| `polarion-mcp.exe` | MCP server and command line | available |
| Polarion MCP Manager | tray app for connections, permissions, approvals and client setup | follows with the tray Manager (Change 4) |
| Installer | per-user setup without admin rights | follows in a later change |
