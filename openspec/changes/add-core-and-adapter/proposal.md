# Proposal: add-core-and-adapter

## Why

The repository is protected and has a CI gate, but no product code yet. Change 1 of the concept
(`docs/konzept/polarion-mcp-konzept.md`, "Dokumentation und OpenSpec") builds the foundation every
Polarion tool needs: the solution, the stdio MCP server, connections with encrypted tokens, the
Polarion REST adapter with automatic detection of what an instance can do, and the guardrails
(permission modes, approval over the named pipe, audit log). The guardrails apply to every tool from
phase 1 on, so they belong in the foundation and not after the tools.

## What Changes

- Solution `PolarionMcp.sln` with `src/PolarionMcp.Core` (net10.0), `src/PolarionMcp.Server`
  (`polarion-mcp.exe`), `src/PolarionMcp.Manager.Core` (net10.0, pipe host without UI) and
  `tests/PolarionMcp.Tests` (xUnit v3). CI builds and tests it (replaces the placeholder job).
- Stdio MCP server `polarion-mcp.exe --stdio` with server instructions listing the visible projects,
  a filtered tool list, `notifications/tools/list_changed` on changes, and English error messages
  without secrets.
- Connections per user under `%LOCALAPPDATA%\PolarionMcpData\`: short name, Polarion URL, token
  (DPAPI, CurrentUser), expiry date with traffic light. No UI yet: a connection is added and its token
  set with the command `polarion-mcp.exe connection add|set-token|remove|list|test`; the token is read
  from stdin, never from the command line.
- Polarion REST adapter (`/rest/v1`, bearer token, HTTPS only, Windows certificate store): paging,
  4 parallel calls, 30 s timeout, one retry on 429/503, HTTP errors mapped to clear messages.
- Capability detection at connection test, at token change and at every server start: interface,
  version (if the instance reports it), page size limit, readable projects, and the features the
  later tools need (bulk read, "changed since" filter, links, field list, history). Undetected
  features hide tools or parameters; a change triggers `notifications/tools/list_changed`.
- Project discovery without configuration: every readable project appears with defaults (visible,
  write switch off); effective rights per project Read yes/no and Write "?" (phase 2 decides).
- System tools `polarion_list_projects` and `polarion_ping`, always allowed.
- Tool permissions as in AzDO MCP: modes Allowed / Ask / Blocked on group, tool, connection and
  project level, safe defaults, effective mode, filtered tool list, blocked calls. Groups of the
  concept are defined now; their tools arrive in Change 2.
- Approval flow over a named pipe restricted to the user's SID: request, 2-minute timeout, "Manager
  not running", instance registration, pause/resume/reload. The Manager side lives in
  `PolarionMcp.Manager.Core`; the window follows in Change 4.
- Audit log: one JSONL file per day, metadata only, 30 days retention, CSV export function.
- Read-only probe `polarion-mcp.exe probe <connection>` for the acceptance test against the company
  instance: prints which endpoints and features answered, writes anonymised sample responses for the
  contract tests. It settles the open points "version endpoint" and "syntax of changed since".

## Capabilities

### New Capabilities

- `mcp-server`: stdio transport, tool listing, project selection, server instructions, errors,
  configuration reload.
- `connections`: connection definition, per-user storage, token protection, expiry status, the
  `connection` command.
- `polarion-adapter`: REST access to Polarion (auth, HTTPS, paging, limits, error mapping).
- `capability-detection`: detection of interface, version and features per connection, project
  discovery, effective rights, the probe command.
- `tool-permissions`: modes, levels, defaults, effective mode, filtered tool list, blocked calls.
- `approval-flow`: named pipe, approval request, timeout, Manager not running, registration, pause.
- `audit-log`: call records, no sensitive content, retention, export.

### Modified Capabilities

- `repository-setup`: the requirement "CI provides the required checks from the start" changes from
  the placeholder to a real restore, build and test of `PolarionMcp.sln`.

## Impact

- New code under `src/` and `tests/`; `ci.yml` build job runs restore, build, test.
- New NuGet packages (owner approval needed, same versions as AzDO MCP): `ModelContextProtocol`
  2.4.0 (Server), `System.Security.Cryptography.ProtectedData` 10.0.x (Core), `xunit.v3` 4.0.3
  (tests).
- No Manager window, no installer, no Polarion requirement tools yet (Changes 2, 4, 5).
