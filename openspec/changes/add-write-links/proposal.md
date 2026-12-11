## Why

Phase 2 part 2 of the concept: besides field values the AI should maintain traceability – add a
missing "verifies" or "parent" link, remove a wrong one – under the guardrails of `add-write-fields`.

## What Changes

- New tool **`polarion_set_links`** (group Write requirements, default Ask): entries of requirement ID,
  link role, target (ID, or PROJECT/ID) and action add (default) or remove.
- Only outgoing links of requirements of the project; only link roles the project reported; targets in
  visible, readable projects of the same connection, and they must exist. No link to itself.
- An existing link is not added again and a missing one is not removed: both are skipped with a reason.
- More than one link: preview first, apply with the `previewId` of exactly these links. One link
  applies directly. At most `writeLimit` links per call.
- Approval lists every link ("XPR-13 · add link XPR-40 (verifies)"). Per link: changed, skipped,
  failed; 403 stops the job.
- Undo through the same journal: added links are removed, removed links are added again.
- Audit records: job ID, requirement IDs, field ID `linkedWorkItems`.

## Capabilities

### New Capabilities

- `write-links`: the link tool, its checks, preview, approval and undo.

### Modified Capabilities

None: write switch, approval with changes, journal, audit metadata and the simulator's link endpoints
come from `add-write-fields`.

## Impact

- Core: `LinkTools`, a shared journal helper in `WriteTools`, link reading helpers of
  `RequirementTools` become internal. No new packages, no new endpoints beyond `add-write-fields`.
