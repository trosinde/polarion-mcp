# write-links Specification

## Purpose
Phase 2, part 2: the AI adds and removes outgoing links of requirements with the guardrails of
write-fields.

## Requirements

### Requirement: Link tool
The server SHALL offer `polarion_set_links` in the group Write requirements where the instance offers
links. Each entry SHALL name a requirement of the project, a link role, a target (ID in the project or
PROJECT/ID) and the action add (default) or remove. The tool SHALL follow the write switch, the
permission and the approval of `write-fields`, and SHALL answer per link changed, skipped with reason,
or failed with error, with a job ID.

#### Scenario: Add one link
- **WHEN** the AI adds a "verifies" link from XPR-13 to XPR-40
- **THEN** the user approves "XPR-13 · add link XPR-40 (verifies)" and the link exists in Polarion

#### Scenario: Remove a link
- **WHEN** the AI removes the "parent" link from XPR-12 to XPR-40
- **THEN** the link is gone

#### Scenario: Requirements only
- **WHEN** an entry starts from a test case
- **THEN** it fails with "not a requirement" and nothing is sent

### Requirement: Link checks
The server SHALL refuse a link role the project did not report, a target project that is not offered
in the same connection, and SHALL fail a link to a missing target or to the requirement itself before
anything is sent. Adding an existing link and removing a missing one SHALL be skipped.

#### Scenario: Unknown role or target
- **WHEN** an entry uses the role "blocks" or the target project "NOPE"
- **THEN** the call fails with the known roles or "Target project “NOPE” is not available"

#### Scenario: Existing or missing link
- **WHEN** the AI adds a link that exists or removes one that does not
- **THEN** the entry is skipped with "link exists already" or "no such link"

### Requirement: Preview for several links
A call with more than one link SHALL default to `dryRun`, change nothing, need no approval and return
a `previewId`; applying more than one link SHALL need the `previewId` of exactly these links. A call
SHALL hold at most `writeLimit` links.

#### Scenario: Several links need a preview
- **WHEN** the AI sends two links without `dryRun`
- **THEN** the answer lists both links and a `previewId`, and nothing is written

### Requirement: Link write errors
A 403 answer SHALL fail that link with "Token has no write access in <project>" and the remaining links
SHALL NOT be attempted.

#### Scenario: Token without write access
- **WHEN** Polarion answers 403 to the first link of a job
- **THEN** the other links are skipped as "not attempted"

### Requirement: Undo links
Undo of a link job SHALL remove the added links and add the removed links again, only for requirements
that did not change since the job.

#### Scenario: Undo links
- **WHEN** the user undoes a job that added XPR-12 → XPR-13 and removed XPR-12 → XPR-40
- **THEN** XPR-12 links only to XPR-40 again
