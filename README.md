# Polarion MCP

Polarion MCP lets AI clients such as Claude Code, Claude Desktop, GitHub Copilot, OpenCode and VS Code read
requirements from Siemens Polarion – under your control: you decide which projects and tools the AI
may use, every call is logged, and nothing needs admin rights.

## What it does

- Reads requirements from one or more Polarion servers through the Polarion REST API: project list,
  documents, fields, requirement IDs, requirement fields and links.
- Returns only requirements – work items whose type is a requirement type of the project – in
  compact answers that fit the AI's context, page by page.
- Detects what each Polarion instance and token support and offers only the tools that work there.
- Keeps the token encrypted for your Windows user and never shows it to the AI.
- Writes an activity log with metadata only: who called which tool on which project, when, and with
  what result.

Writes field values and links of existing requirements when you switch writing on for a project: preview
first, your approval for every change by default, no overwriting of newer changes, and undo.

## What it needs

- Windows 10 or 11. No admin rights, no .NET installation.
- A Polarion server with the REST API enabled, and a personal access token with read access to the
  projects you want to use.
- An MCP client: Claude Code, Claude Desktop, GitHub Copilot CLI, VS Code with Copilot or OpenCode.

## Quick start

The manual's [Getting started](docs/manual/02-getting-started.md) chapter walks you through these
steps with screenshots of what you should see at each one.

```powershell
# 1. Run PolarionMcp-win-Setup.exe from the latest release, then name the installed server
Set-Alias polarion-mcp "$env:LOCALAPPDATA\PolarionMcp\current\polarion-mcp.exe"

# 2. Add a connection; the token is asked for without echo and tested before it is saved.
#    Any Polarion URL works: the server root, …/polarion, or a project page (…/polarion/#/project/PROJ-X/home).
#    If the token may not list all projects, name each one (ID or project URL): --project PROJ-X (repeatable),
#    or later polarion-mcp connection add-project POLARION PROJ-Y – all projects of a server share one connection
polarion-mcp connection add POLARION --url https://polarion.example.local/polarion

# 3. Check the requirement types the detection proposed for a project
polarion-mcp project types POLARION/PROJ-X

# 4. Register the server with your MCP client, for example Claude Code
claude mcp add --scope user polarion -- "$env:LOCALAPPDATA\PolarionMcp\current\polarion-mcp.exe" --stdio
```

Then ask the AI, for example: "Which system requirements of PROJ-X are still in draft?"

![A chat in which the user asks which system requirements of PROJ-X are in draft and the AI calls polarion_list_requirement_ids](docs/manual/images/chat-requirement-ids.svg)

*Illustration: real tool call and result against a test server; the AI's wording varies.*

## Tools

| Tool | Permission group | Purpose |
|---|---|---|
| `polarion_list_projects` | System | Connections and the projects the AI may use, with rights and token status |
| `polarion_ping` | System | Whether the servers answer, with interface, version and detected features |
| `polarion_list_documents` | Read structure | Documents (LiveDocs) of a project with space, ID and title |
| `polarion_list_fields` | Read structure | Fields of a requirement type with data type and allowed values, plus requirement types and link roles |
| `polarion_list_requirement_ids` | Read requirements | Only requirement IDs plus the total, page by page, with filters |
| `polarion_get_requirements` | Read requirements | Up to 200 requirements per call with exactly the chosen fields |
| `polarion_get_links` | Read requirements | Linked work items per requirement with role, direction, type and title |

A tool is offered only where the Polarion instance supports it.

## Safety

- **Read first.** The read tools send only HTTP GET requests; tests check this for every tool. Only
  the write tools change data, and only in projects with writing switched on.
- **Your permissions.** Each tool group, tool, connection and project can be Allowed, Ask or
  Blocked. Read groups start as Allowed; write tools start as Ask.
- **Token protection.** The token is encrypted with Windows DPAPI for your user and is never
  written in plain text, logged, or shown in a tool result.
- **No copy of your data.** The server keeps no cache and no index; every answer comes fresh from
  Polarion.
- **Activity log.** Every call is logged with metadata only: no field values, no texts.

Report a vulnerability as described in [SECURITY.md](SECURITY.md).

## Status

The MCP server and its command line work: connections and tokens, requirement types, all read tools,
permissions, the activity log and the probe. The Windows tray app Polarion MCP Manager does all of
this with a user interface and shows approvals. Install it with `PolarionMcp-win-Setup.exe` from the
[latest release](https://github.com/trosinde/polarion-mcp/releases) (per user, no admin rights,
updates included) or use the portable zip; see [Installation](docs/manual/03-installation.md).

![Polarion MCP Manager, Overview: server running, calls today, connections and MCP clients](docs/manual/images/manager-overview.png)

## More

- [User manual](docs/manual/README.md)
- [Developer guide](docs/developer.md): build, tests, simulator
- [Security policy](SECURITY.md)
- [Concept](docs/konzept/polarion-mcp-konzept.md) (German, historical)
