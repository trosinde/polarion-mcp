# Design

## Context

Polarion REST: `POST /projects/{p}/workitems/{id}/linkedworkitems` with a JSON:API array of
`{attributes: {role}, relationships: {workItem: {data: {id: "PROJ/ID"}}}}`;
`DELETE …/linkedworkitems/{role}/{targetProject}/{targetId}`. `PolarionWriter` already sends both.

## Decisions

**L1 Outgoing only.** A link belongs to its source in Polarion; incoming links of a requirement are
outgoing links of another item, maybe not a requirement. The tool changes only links whose source is
a requirement of the project.

**L2 No `updated` check.** A link change does not overwrite a value: adding checks that the link is
missing, removing that it exists, right before the preview and the write. This replaces the overwrite
protection of field changes.

**L3 Targets.** Any work item type (a requirement may link to a test case); in the same project or in
an offered project of the same connection; must exist. Removing does not check the target: a link to a
deleted item must be removable.

**L4 Preview ID.** Hash of project and the sorted (source, action, role, target) entries, like W1.

**L5 Undo.** The journal keeps per source the added and removed link keys `role|project|id`; undo
deletes the added ones and creates the removed ones, only for sources unchanged since the job.

## Risks / Trade-offs

- [Polarion refuses a role for the source or target type] → failed per link with Polarion's message.
- [Link roles not reported by the instance] → the tool refuses: it cannot check the role.
