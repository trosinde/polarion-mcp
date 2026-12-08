# Developer guide

How to build, test and try out Polarion MCP from a source checkout. The behaviour is specified under
`openspec/specs/` (after a change is archived) and `openspec/changes/` (work in progress).

## Prerequisites

- .NET 10 SDK (see `global.json`). A per-user install is enough, no admin rights needed.
- Windows for running the server against a real Polarion: tokens are protected with DPAPI.
  Building and the test suite also run on Linux and macOS (DPAPI and pipe-ACL tests are skipped there).

## Build and test

```powershell
dotnet build PolarionMcp.sln -c Release          # warnings are errors
dotnet run --project tests/PolarionMcp.Tests -c Release
dotnet run --project tests/PolarionMcp.Tests -c Release -- -method "*ApprovalFlowTests*"   # a subset
openspec validate --all --strict
```

The tests need no Polarion. They use an in-process fake of the REST API (`FakePolarion` in
`tests/PolarionMcp.Tests/TestSupport.cs`) and a temporary data folder per test. A Polarion simulator
for end-to-end tests follows in a later change.

CI (`.github/workflows/ci.yml`) runs the same build and tests on `windows-latest` and reports failed
tests as annotations; `OpenSpec validate` runs on Linux. Both checks are required for a merge.

## Data folder

All user data lives in `%LOCALAPPDATA%\PolarionMcpData\`:

| File | Content |
|---|---|
| `connections.json` | connections, detection results, project settings (no tokens) |
| `permissions.json` | permission modes per group, tool, connection and project |
| `settings.json` | server settings such as the response budget (optional; missing means defaults) |
| `secrets\<id>.bin` | the token of a connection, DPAPI-encrypted (CurrentUser) |
| `logs\audit-<date>.jsonl` | audit log, metadata only, kept 30 days |

Set `POLARIONMCP_DATA` to another folder to keep a test setup apart from your real one:

```powershell
$env:POLARIONMCP_DATA = "$env:TEMP\polarion-mcp-try"
```

`POLARIONMCP_PIPE` overrides the name of the pipe to Polarion MCP Manager (tests only).

## Connections

The token is read from stdin – typed without echo, or piped – and never passed as an argument.
`add` and `set-token` first test the token against the server and save nothing if it fails.

```powershell
dotnet run --project src/PolarionMcp.Server -- connection add POLARION --url https://polarion.example.local/polarion --expires 2027-02-01
dotnet run --project src/PolarionMcp.Server -- connection list
dotnet run --project src/PolarionMcp.Server -- connection test POLARION
dotnet run --project src/PolarionMcp.Server -- connection set-token POLARION
dotnet run --project src/PolarionMcp.Server -- connection remove POLARION
```

`add`, `test` and `set-token` also read the work item types and link roles of every readable
project and propose the requirement types (see below). The server refreshes them in the background
at start for projects whose types are missing or older than 24 hours.

## Requirement types

The tools return only requirements: work items whose type is a requirement type of the project.
The detection proposes them automatically – a type whose ID or name, split into words at camelCase,
`_`, `-` and spaces, has the word `req` or a word starting with `requirement` (`sysReq`,
`softwareRequirement`, "System Requirement"; not `changeRequest`). Check and correct the mapping
per project:

```powershell
dotnet run --project src/PolarionMcp.Server -- project types POLARION/PROJ-X                  # show
dotnet run --project src/PolarionMcp.Server -- project types POLARION/PROJ-X --set spec,sysReq # manual
dotnet run --project src/PolarionMcp.Server -- project types POLARION/PROJ-X --auto            # back to automatic
```

A manual mapping is never overwritten by the detection. Running servers notice the change and send
`notifications/tools/list_changed`.

## Tools

| Tool | Group | What it returns |
|---|---|---|
| `polarion_list_projects`, `polarion_ping` | System | connections, projects, rights, detected features |
| `polarion_list_documents` | Read structure | documents (space, ID, title); only where "document list" is detected |
| `polarion_list_fields` | Read structure | fields of a requirement type, its requirement types and link roles; source "fields metadata" (Polarion 2512+) or "sample of N requirements" |
| `polarion_list_requirement_ids` | Read requirements | only IDs plus total, paged with `nextCursor`; filters `type`, `status`, `query`, `changedSince`, `document` |
| `polarion_get_requirements` | Read requirements | up to 200 IDs with the chosen fields (default title, type, status, updated; `all`); rich text as plain text |
| `polarion_get_links` | Read requirements | linked work items with role, direction, ID, type and title; targets without read access are left out and counted in `notes` |

`polarion_get_history` is not offered: the REST API has no history yet.

Every answer is compact JSON with `summary`, `total`, `more` and the items, without empty fields,
and stays within the response budget. List tools continue with `nextCursor`, package tools return
the IDs that did not fit in `remainingIds`. The budget is set in `settings.json`:

```json
{ "schema": 1, "responseBudgetChars": 60000 }
```

Allowed are 10 000 to 500 000 characters; other values and unreadable files fall back to 60 000
with a warning on stderr. A change applies from the next tool call.

## Probe

`probe` sends a fixed set of GET requests (no writes) and prints one line per endpoint with status,
duration and what the result decides. With `--out` it writes the answers anonymised (IDs, names,
texts, URLs and dates replaced) so they can be shared to adjust the detection:

```powershell
dotnet run --project src/PolarionMcp.Server -- probe POLARION --out probe-results
```

Check the files before you share them.

Some REST paths are assumptions from the Siemens docs until the probe confirms them at a real
instance: incoming links (`linkedWorkItems:<ID>` query), link roles (options of `linkedWorkItems`),
fields metadata (project and global path), spaces, documents and document parts. Each has a fallback
or turns the feature off; a wrong path hides a tool or parameter but never breaks other tools.

## Running the server

MCP clients start the server themselves:

```powershell
dotnet run --project src/PolarionMcp.Server -- --stdio
```

stdout belongs to the MCP protocol; all diagnostics go to stderr. Without Polarion MCP Manager,
calls whose permission is "Ask" are refused ("Polarion MCP Manager not running – approval not
possible"); "Allowed" calls work.

## Layout

| Path | What |
|---|---|
| `src/PolarionMcp.Core` | connections, secrets, REST client, detection, permissions, settings, tools, audit log |
| `src/PolarionMcp.Server` | `polarion-mcp` executable: stdio host, `connection`, `project` and `probe` commands |
| `src/PolarionMcp.Manager.Core` | pipe host for Polarion MCP Manager (approvals, instances, pause/reload) |
| `tests/PolarionMcp.Tests` | xUnit v3, run as an executable |
