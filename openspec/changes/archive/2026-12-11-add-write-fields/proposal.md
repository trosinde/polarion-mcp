## Why

Phase 1 reads requirements. Phase 2 of the concept lets the AI change field values of existing
requirements – single ones or a package – under the same guardrails: write switch per project, group
"Write requirements" on Ask by default, approval with every change, protection against overwriting a
newer change, and an undo. Links follow in their own change (`add-write-links`).

## What Changes

- New tool **`polarion_update_fields`** (group Write requirements): per requirement the `updated`
  value the AI read and the new field values. More than one requirement: preview first (`dryRun`,
  default for packages) with old → new per field and a `previewId`; applying needs the same changes
  and that `previewId`. One requirement applies directly.
- **Validation before anything goes to Polarion:** only field IDs of the requirement types, only
  writable data types (text, rich text, enum, boolean, number, date), enum values against the allowed
  values, required fields cannot be emptied, at most `writeLimit` requirements per call (settings,
  default 100). Rich text takes plain text.
- **Overwrite protection:** a requirement whose `updated` changed since the AI read it is skipped and
  reported.
- **Approval:** in mode Ask the server asks once it knows the changes; the approval window lists every
  change ("XPR-12 · status: open → done"). A preview needs no approval.
- **Result** per requirement: updated, skipped (with reason) or failed (with error); 403 →
  "Token has no write access in <project>" and the rest is not attempted. A job ID names the job.
- **Undo:** the old values of each job are kept DPAPI-encrypted in `PolarionMcpData\changes\` for 30
  days. "Undo change" in the Manager's log and `polarion-mcp undo <job ID>` show what changes back and
  ask first; requirements changed since the job are left alone.
- **Write switch:** `polarion-mcp project write <connection>/<project> on|off` and "Writing" in the
  Manager's Projects view. New projects stay off.
- **Adapter:** `PolarionWriter` is the only code that sends PATCH, POST or DELETE.
- **Audit log:** write records carry the job ID, the requirement IDs and the field IDs – never values.
- **Simulator:** token `sim-token-write` may PATCH work items and POST/DELETE links; the other tokens
  get 403.

## Capabilities

### New Capabilities

- `write-fields`: the write tool, preview, overwrite protection, approval with changes, undo, write switch.

### Modified Capabilities

- `polarion-simulator`: write endpoints for the write token instead of "only GET".
- `server-settings`: `writeLimit`.
- `approval-flow`: changes in the approval request and window.
- `audit-log`: job ID, requirement IDs and field IDs of write records.

## Impact

- No new packages. Core: `PolarionWriter`, `WriteTools`, `WriteJournal`, `UndoService`; Server:
  `project write`, `undo`; Manager: write switch, change list, undo in the log.
- The write right of a token stays "?" until a write answers 403: Polarion's REST API offers no
  harmless write test.
