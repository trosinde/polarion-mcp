# Design

## Context

Polarion REST (Siemens OpenAPI): `PATCH /projects/{p}/workitems/{id}` with a JSON:API document whose
`attributes` hold the new values; 204 on success. Rich text is `{type: "text/html", value}`. There is
no revision check in the request, so the server compares `updated` itself.

## Decisions

**W1 Stateless preview.** The `previewId` is a hash of project and the requested changes (IDs, `updated`
values, fields and values). Applying recomputes it: equal hash = exactly the previewed changes. No
state between the calls, as `CLAUDE.md` demands.

**W2 Approval inside the handler.** The pipeline normally asks before the handler. Write tools ask
from the handler through `ToolInvocation.ConfirmAsync`, after reading and validating, so the request
carries the real changes. `ApprovalRequest.Changes` holds item, field, old and new value (cut at 200
characters); the pipe stays local and the values never reach the log. A preview (`dryRun`) needs no
approval; Blocked still applies.

**W3 Overwrite protection by `updated`.** The AI passes the `updated` value it read; the server reads
the current one before writing and skips the requirement when they differ. A small race between read
and PATCH remains; Polarion offers no conditional PATCH.

**W4 Writable types.** string, text, rich text, enum (single value), boolean, integer, float, date,
datetime. Not written: `id`, `type`, `project`, `created`, `updated`, `author`, `resolvedOn`,
`outlineNumber`, `module`, and references, lists, links, tables. Changing `type` would move the item
out of the requirement scope; `status` may be refused by a workflow and is reported per requirement.

**W5 Undo data.** Old values are customer data, so not in the audit log. One file per job in
`PolarionMcpData\changes\<job ID>.bin`, encrypted with the token protector (DPAPI, CurrentUser),
deleted after 30 days with the log. The file also keeps `updated` right after the job: undo writes
back only items that did not change since. Undo is a user action (Manager or CLI) with a confirmation,
not an AI tool, and is logged as tool `undo` with the job ID.

**W6 Errors.** 401 ends the call like a read. 403 on a write → "Token has no write access in <project>"
and the remaining items are not attempted. Other errors fail only their requirement.

**W7 Write right.** Stays "?" after detection: there is no harmless write test in the REST API.

## Risks / Trade-offs

- [Workflow refuses a status] → failed per requirement with Polarion's message.
- [Enum inferred from samples without options] → Polarion validates; failure per requirement.
- [Polarion marks AI changes] → not offered by the REST API; changes appear under the token's user.
