# 8. Activity log

Every tool call is recorded, whatever its result: allowed, denied, blocked, waiting for approval or
failed.

## Where

`%LOCALAPPDATA%\PolarionMcpData\logs\audit-<date>.jsonl`, one file per day, one JSON object per line.
Files older than 30 days are deleted.

## What

| Field | Example |
|---|---|
| time | 2026-12-08T09:14:03+01:00 |
| client | Claude Code |
| tool | `polarion_get_requirements` |
| connection, project | `POLARION`, `PROJ-X` |
| duration | 412 ms |
| outcome | Ok, Error, Denied, Pending, Blocked |
| result | "OK", "403 No access", "denied", "waiting for approval" |
| items | number of requirements, projects or links in the answer |

The log holds metadata only: no field values, no requirement texts, no tokens.

## Viewing the log

Follows with the tray Manager (Change 4). Until then, open the files in any text editor.
