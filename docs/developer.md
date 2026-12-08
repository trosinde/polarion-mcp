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

## Probe

`probe` sends a fixed set of GET requests (no writes) and prints one line per endpoint with status,
duration and what the result decides. With `--out` it writes the answers anonymised (IDs, names,
texts, URLs and dates replaced) so they can be shared to adjust the detection:

```powershell
dotnet run --project src/PolarionMcp.Server -- probe POLARION --out probe-results
```

Check the files before you share them.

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
| `src/PolarionMcp.Core` | connections, secrets, REST client, detection, permissions, tool runtime, audit log |
| `src/PolarionMcp.Server` | `polarion-mcp` executable: stdio host, `connection` and `probe` commands |
| `src/PolarionMcp.Manager.Core` | pipe host for Polarion MCP Manager (approvals, instances, pause/reload) |
| `tests/PolarionMcp.Tests` | xUnit v3, run as an executable |
