# 9. Activity log

The activity log answers the question "what did the AI do in Polarion on my behalf?". Every tool
call is recorded, whatever its result: allowed, denied, blocked, waiting for approval or failed.
Use it to check what an AI session read, or to see why a call failed.

## An example

Each line is one call. The first line below is a successful read of links in `PROJ-X`, the second a
connection check, the third a call that the permissions blocked:

![The last three lines of the activity log: polarion_get_links Ok, polarion_ping Ok and polarion_list_requirement_ids Blocked for PROJ-Y](images/cli-audit-log.svg)

The command in the screenshot shows the last three entries of a day's file; use the date of the day
you are interested in.

## Where

`%LOCALAPPDATA%\PolarionMcpData\logs\audit-<date>.jsonl`, one file per day, one JSON object per line.
Files older than 30 days are deleted.

## What

| Field | Example |
|---|---|
| time | 2026-12-08T09:14:03+01:00 |
| client | the name the AI client reports, for example `claude-code` |
| tool | `polarion_get_requirements` |
| connection, project | `POLARION`, `PROJ-X` |
| duration | 412 ms |
| outcome | Ok, Error, Denied, Pending, Blocked |
| result | "OK", "403 No access", "denied", "waiting for approval" |
| items | number of requirements, projects or links in the answer |

The log holds metadata only: no field values, no requirement texts, no tokens.

## Viewing the log

"Log" in the Manager shows the calls with filters for period, client, project and result, and a
summary line. "Export CSV" saves what the filter shows; "Open folder" opens the log folder. The files
are plain JSON lines, so any text editor works as well.

![Log: tool calls of today with client, tool, project, items, duration and result](images/manager-log.png)
