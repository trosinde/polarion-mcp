# audit-log Specification

## Purpose
Every tool call is recorded locally as metadata only (who, what, where, how long, result), kept 30 days and exportable as CSV, so the user can trace what AI clients did in Polarion.

## Requirements

### Requirement: Call records

Every tool call SHALL produce one record with time, client name (from MCP `clientInfo`), tool,
connection, project, duration, number of items and result (OK, error code with short text, "denied",
"blocked", "waiting for approval"). Records SHALL be appended as JSON lines to one file per day under
`%LOCALAPPDATA%\PolarionMcpData\logs\`, also when several server instances write at the same time.

#### Scenario: Successful call logged

- **WHEN** Claude Code calls `polarion_list_projects` and it returns 12 projects in 0.4 s
- **THEN** a record with client "Claude Code", tool `polarion_list_projects`, connection, duration
  0.4 s, 12 items and result OK is written

#### Scenario: Concurrent instances

- **WHEN** two server instances write records at the same time
- **THEN** both records are complete and no line is interleaved

### Requirement: No sensitive content

Records SHALL NOT contain tokens, Authorization headers, field values or requirement texts.
Requirement IDs and field IDs MAY be logged.

#### Scenario: Only IDs

- **WHEN** a call reads requirements `XPR-12` and `XPR-40`
- **THEN** the record may contain these IDs but no title or description

### Requirement: Retention

Log files older than 30 days SHALL be deleted when a server instance or the Manager starts.

#### Scenario: Old file removed

- **WHEN** a server starts and a 31-day-old log file exists
- **THEN** that file is deleted

### Requirement: Export

`PolarionMcp.Core` SHALL export records filtered by time, client, tool, connection, project and
result as CSV (UTF-8 with header row) to a path the caller chooses.

#### Scenario: Export filtered

- **WHEN** records of `XPR_FW` and `LAB` exist and the export is filtered to `XPR_FW`
- **THEN** the CSV contains only `XPR_FW` records
