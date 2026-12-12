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
| job, requirements, fields | for changes only: the job ID, the changed requirement IDs and field IDs |

The log holds metadata only: no field values, no requirement texts, no tokens. The old values for
"Undo change" are kept apart, encrypted ([chapter 11](11-data-and-privacy.md)).

## Viewing the log

"Log" in the Manager shows the calls with filters for period, client, project and result, and a
summary line. Select a call to see its details on the right. For a change, "Undo change" there sets
the old values again after you confirm ([chapter 6](06-tools-and-permissions.md#undo)). "Export"
saves what the filter shows as CSV; "Open folder" opens the log folder. The files
are plain JSON lines, so any text editor works as well.

![Log: tool calls of today with client, tool, project, items, duration and result](images/manager-log.png)
