<div align="center">

# Polarion MCP Manager

**Siemens Polarion for your AI assistant – you decide what it may do.**

![Overview of Polarion MCP Manager: MCP server running, calls and requirements read today, connections with their projects, open approvals and the MCP clients](docs/manual/images/manager-overview.png)

</div>

You no longer want to page through LiveDocs and filter work item tables but simply ask – in Claude Code, Claude
Desktop, GitHub Copilot (CLI or VS Code) or OpenCode. Polarion MCP Manager connects your AI assistant to your Polarion
server and gives it your requirements: IDs, fields, documents and links, in answers that fit its context. Your personal
access token stays encrypted on your computer, and you decide what the assistant may read, change or only do after
your approval. For Windows, without admin rights.

> The newest version is under [Releases](https://github.com/trosinde/polarion-mcp/releases/latest) – with setup,
> portable version and the manual as PDF.

## Why Polarion MCP Manager

### Connected in a minute

Paste any Polarion address – the server, `…/polarion` or a project page – and your token. The Manager tests the token
before it saves it, finds the projects you may read and what this Polarion instance supports. If your token may not
list all projects, you name the project and it is added to the same connection.

![Page Connections & tokens: the connection POLARION with its server URL, the token status and the connection test with the detected features](docs/manual/images/manager-connections.png)

### Only requirements, and the right ones

For every project the Manager proposes which work item types are requirements, and you confirm or change them. The
assistant then gets only requirements – no tasks, no defects – page by page, with exactly the fields it asks for.

![Page Projects & fields: the projects visible to the AI and the requirement types of PROJ-X, checked by the automatic detection](docs/manual/images/manager-projects.png)

### You decide what the AI may do

Reading is allowed, writing is off per project at first. Every tool group, tool, connection and project is set to
“Allowed”, “Ask” or “Blocked”. With “Ask”, an approval window shows the change before it happens; a change can be
undone.

![Page Tools & permissions with the modes Allowed, Ask and Blocked per group, tool, connection and project](docs/manual/images/manager-permissions.png)

### One click for your assistant

The page “MCP clients” adds the server to Claude Code, Claude Desktop, GitHub Copilot CLI, VS Code or OpenCode (1.x
and 2.x, also in WSL) with one click – without editing JSON by hand. Or you copy a ready prompt, and the assistant sets
up the server itself.

![Page MCP clients with the program path and one card per tool with its setup status](docs/manual/images/manager-clients.png)

### Every call in the log

You see who asked what, in which project, when and with what result. The log keeps metadata only – never field
values, texts or your token – and nothing is copied: every answer comes fresh from Polarion.

![Log with the tool calls of the AI clients per project, their result and duration](docs/manual/images/manager-log.png)

## Before and after

**Before:** open the system requirements document in Polarion, filter by type and status, copy the IDs into a list.

**After:** one question to the assistant:

```text
Which system requirements of PROJ-X are still in draft?
```

## Get started

1. **Download and install** – download `PolarionMcp-win-Setup.exe` from the
   [newest release](https://github.com/trosinde/polarion-mcp/releases/latest) and start it with a double-click. No
   admin prompt appears; the Manager then starts in the notification area of the taskbar.
2. **Add a connection** – under “Connections & tokens”, paste your Polarion address (e.g.
   `https://polarion.example.local/polarion`) and your personal access token, and choose “Test and save”.
3. **Check your projects** – under “Projects & fields”, choose the projects the assistant may use and confirm their
   requirement types.
4. **Connect your assistant** – on the page “MCP clients”, add the server to your assistant with one click and
   restart it. Then ask: “Which Polarion projects do you know?”

The manual's [Getting started](docs/manual/02-getting-started.md) walks you through these steps with pictures.

It also works without installing: unpack `PolarionMcp-<version>-portable.zip` into a folder of its own and start
`PolarionMcp.Manager.exe` (without automatic updates).

Windows shows “Windows protected your PC”, or a company policy blocks the program? The chapter
[Installation](docs/manual/03-installation.md) of the manual describes what to do.

## Learn more

- **Manual** – as PDF in the [newest release](https://github.com/trosinde/polarion-mcp/releases/latest); source in
  [docs/manual](docs/manual/README.md)
- **Tools** – what the assistant can call, with example questions:
  [Tools and permissions](docs/manual/06-tools-and-permissions.md)
- **Security and data** – [Approvals](docs/manual/07-approvals.md) · [Data and privacy](docs/manual/11-data-and-privacy.md)
- **Development** – build, tests, simulator and release: [docs/developer.md](docs/developer.md)

## Roadmap

Done:

- **MCP server** – Polarion REST API, token encrypted (DPAPI), log with metadata only
- **Requirement tools** – projects, documents, fields, requirement IDs, requirements and links, page by page
- **Detection** – each Polarion instance and token is checked; only tools that work there are offered
- **Tool permissions** – “Allowed”, “Ask”, “Blocked” per group, tool, connection and project, with approval window
- **Writing** – field values and links of existing requirements, with preview, approval and undo
- **Tray manager** – connections, tokens, projects, permissions, approvals and clients without JSON
- **Windows packages** – per-user setup without admin rights, automatic updates and portable ZIP
- **Restricted tokens** – tokens that may not list projects, and any pasted Polarion address
- **Unified client page** – one card per tool (Claude, GitHub Copilot, OpenCode), Copilot CLI, OpenCode 1.x/2.x and WSL
- **Security scanning** – CodeQL, dependency scan and SBOM in every release

Waiting for Siemens: the history of a requirement, as soon as the Polarion REST API offers it.

Every change is first described in [`openspec/changes/`](openspec/changes) and then implemented – see
[docs/developer.md](docs/developer.md).

## Project

Privacy: everything stays on your computer – token encrypted, no telemetry, no copy of your requirements; the Manager
only talks to your Polarion (and to GitHub for updates).
· [Contributing](CONTRIBUTING.md) · [Report a vulnerability](SECURITY.md) · License: [MIT](LICENSE)
