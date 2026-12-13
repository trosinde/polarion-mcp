# 1. Introduction

Polarion MCP lets an AI assistant read your requirements in Siemens Polarion. You ask in plain
language – "Which system requirements of PROJ-X are still in draft?" – and the AI fetches the
answer from Polarion itself, with your rights, instead of you copying requirements into the chat.

## How it works

```text
You ──question──▶ AI client ──tool call──▶ polarion-mcp.exe ──REST API, your token──▶ Polarion
    ◀──answer───           ◀──result─────                   ◀──────────────────────
```

An AI client – Claude Code, Claude Desktop, GitHub Copilot CLI, VS Code with Copilot or OpenCode – starts the program
`polarion-mcp.exe` on your computer and talks to it through the Model Context Protocol (MCP). The
program offers the AI a small set of tools, such as "list the requirement IDs of a project" or
"read these requirements". When the AI calls one, the program checks your permissions, calls the
Polarion REST API with your token and returns the result.

A typical exchange looks like this:

![A chat in which the user asks which system requirements of PROJ-X are in draft and the AI calls polarion_list_requirement_ids](images/chat-requirement-ids.svg)

*Illustration: real tool call and result against a test server; the AI's wording varies.*

To set it up, follow [chapter 2](02-getting-started.md).

## What you control

- **Which servers and projects.** You add the connections; each readable project appears and can be
  hidden.
- **Which tools.** Each tool group, tool, connection and project can be Allowed, Ask or Blocked.
- **What counts as a requirement.** Per project you see and correct which work item types are
  requirement types.
- **What happened.** The activity log records every call with metadata only.

## What it does not do

- It does not write to a project unless you switch writing on for that project. Even then each change
  waits for your approval unless you allow the write tool ([chapter 6](06-tools-and-permissions.md)).
- It does not create, delete or move requirements; it changes field values and links of existing ones.
- It keeps no copy of your requirements: no cache, no index. Every answer comes fresh from Polarion.
- It does not pass your token to the AI.

## Parts

| Part | What | Status |
|---|---|---|
| `polarion-mcp.exe` | MCP server and command line | available |
| Polarion MCP Manager | tray app for connections, permissions, approvals and client setup | available as a portable build |
| Installer | per-user setup without admin rights | follows in a later change |
