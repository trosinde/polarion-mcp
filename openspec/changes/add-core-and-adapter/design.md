# Design: add-core-and-adapter

## Context

See proposal.md – Why. The foundation follows AzDO MCP v2 (`trosinde/AzDO-mcp`, specs `mcp-server`,
`connections`, `tool-permissions`, `approval-flow`, `audit-log`) and is adapted to Polarion where the
concept says so: no project aliases (Polarion project IDs are short already), no setup per project
("Ohne Konfigurieren"), REST only, read-only in phase 1. Development happens without a Polarion
instance; the company instance is reached only through the probe command at the acceptance test.

## Goals / Non-Goals

**Goals**
- A server that a client can start, that lists projects and answers `polarion_ping`, with every
  guardrail active.
- Everything except DPAPI and the named pipe ACL testable on Linux (`net10.0` projects).
- A probe that settles the open Polarion questions in one run at the company.

**Non-Goals**
- Requirement tools (`polarion_list_documents`, `polarion_list_fields`, `…_requirement_ids`,
  `…_get_requirements`, `…_get_links`): Change 2.
- Polarion simulator, README, manual: Change 3. Manager window and tray: Change 4. Installer: Change 5.
- Write tools: phase 2.

## Decisions

### D1 – Project layout

| Project | Target | Content |
|---|---|---|
| `src/PolarionMcp.Core` | net10.0 | connections store, `ISecretProtector` + DPAPI, `PolarionClient`, detection, permissions, audit log, tool catalogue, tool runtime (guardrail pipeline) |
| `src/PolarionMcp.Server` | net10.0 | `polarion-mcp.exe`: `--stdio`, `connection …`, `probe …`; MCP SDK glue only |
| `src/PolarionMcp.Manager.Core` | net10.0 | pipe host (`ManagerHost`): registrations, approval queue, pause/resume/reload |
| `tests/PolarionMcp.Tests` | net10.0 | xUnit v3, runs as executable (`dotnet run --project`) |

The server is `net10.0` (not `-windows`) so that its tests run on Linux; Windows-only parts
(`ProtectedData`, pipe ACL) sit behind interfaces and are guarded with `OperatingSystem.IsWindows()`.
On another OS the server starts but reports "Windows only: token storage needs DPAPI" for any call
that needs a token.

### D2 – Guardrail pipeline

Every tool call passes one pipeline in `PolarionMcp.Core` before its handler runs:
pause check → project resolution → visibility → capability → effective mode
(hierarchy, write switch, rights) → approval (Ask) → handler → audit record. Handlers only get a
resolved `ProjectContext` and a `PolarionClient`; they cannot bypass the pipeline. The same pipeline
serves Change 2 tools unchanged.

### D3 – Storage files

`%LOCALAPPDATA%\PolarionMcpData\` (or `POLARIONMCP_DATA`):
- `connections.json` – schema 1: connections (short name, URL, expiry, lead time), detection result
  per connection, projects per connection (ID, name, visible, write switch, rights).
- `permissions.json` – schema 1: modes per group/tool, per connection, per project.
- `secrets\<connection id>.bin` – DPAPI blob; the connection id is a GUID, so renaming a connection
  does not touch the secret.
- `logs\audit-YYYY-MM-DD.jsonl`, `logs\server-YYYY-MM-DD.log` (diagnostics, rotation by day).

Atomic writes: write to `*.tmp`, flush, `File.Replace`/`File.Move(overwrite)`. A named mutex
`Local\PolarionMcp-config-<SID>` serialises writers across processes.

### D4 – Reload

Before each tool call the server compares the last write time of `connections.json` and
`permissions.json` with the cached values and reloads on change. The Manager's "reload" command over
the pipe forces it. If the computed tool list or project list differs, the server sends
`notifications/tools/list_changed`. Same approach as AzDO MCP (mtime check, cheap, no file watcher).

### D5 – Detection

Run at `connection add`, `set-token`, `test`, and at server start (in the background, max 15 s; until
it finishes the last stored result is used). GET calls:

| Feature | Call | Yes when |
|---|---|---|
| REST API | `GET /rest/v1/projects?page[size]=1` | 200 with JSON:API body |
| Page size limit | `GET /rest/v1/projects?page[size]=1000` | 200 → 1000 accepted, else limit from the error or 100 |
| Version | response header `X-Polarion-Version` or `GET /rest/v1/…` found by the probe | value present (else "unknown") |
| Readable projects | `GET /rest/v1/projects` (all pages) | listed |
| Bulk read | `GET /projects/{p}/workitems?query=id:(A B)&fields[workitems]=@basic` on the first readable project | 200 |
| Changed since | `GET /projects/{p}/workitems?query=updated:[<date> TO *]&page[size]=1` | 200 |
| Links | `GET /projects/{p}/workitems/{id}/linkedworkitems?page[size]=1` on one work item | 200 |
| Field list | `GET /projects/{p}/workitems/fields/…/actions/getAvailableOptions` for `status` | 200 |
| History | – | always "no" (concept: path C, postponed) |

The exact paths for version, field options and the "changed since" syntax are confirmed by the probe
(open points of the concept); the table is the starting assumption, kept in one class
(`CapabilityDetector`) so that the probe result changes only that class.

### D6 – Tool catalogue now, tools later

`ToolCatalog` defines all phase 1 tools with group, feature dependency and write flag, but only the
two System tools have handlers in this change. Tools without a handler are not listed. This lets the
permission model, the filtered listing and its tests cover the real groups from the start.

### D7 – Approval transport

One pipe `\\.\pipe\PolarionMcp-<SID>` whose ACL grants access to the current user's SID only
(an explicit `PipeSecurity`: `PipeOptions.CurrentUserOnly` would grant the token owner, which in an
elevated process is the Administrators group); messages are length-prefixed UTF-8 JSON (`register`, `heartbeat`,
`approve-request`, `approve-response`, `approve-cancel`, `pause`, `resume`, `reload`, `state`, `show`,
`exit`). The server keeps one client connection with reconnect every 5 s. `PolarionMcp.Manager.Core`
contains `ManagerHost`: it raises `ApprovalRequested`/`ApprovalClosed` and takes the answer through
`RespondAsync`, which the WPF window wires up in Change 4; tests answer through `RespondAsync`
directly. Same message set as AzDO MCP.

### D8 – Secret scrubbing

`SecretScrubber` replaces every known token, `Authorization: …` header value and Base64 DPAPI blob
with `***`. All exception texts that reach a tool result, stderr or a log file pass through it.

### D9 – Packages

Only the three packages named in the proposal, versions pinned in `Directory.Packages.props`, same as
AzDO MCP. `HttpClient`, `System.Text.Json` (source generator) and named pipes come with .NET.

## Risks / Trade-offs

- **Detection paths are assumptions** (D5) → the probe confirms them at the company before Change 2
  relies on them; until then the simulator in Change 3 follows the OpenAPI spec.
- **Startup detection slows the first call** → it runs in the background with the stored result as
  fallback.
- **No Manager window until Change 4** → mode "Ask" denies with "Manager not running"; defaults keep
  all read groups "Allowed", so phase 1 tools work.
- **.NET 10 SDK not on the dev machine** → installed per user with `dotnet-install.sh`; CI builds on
  `windows-latest`.

## Open Questions

- Polarion version endpoint and "changed since" syntax: answered by the probe (task 7.2) at the
  company; not blocking for this change.
