# write-fields Specification

## Purpose
Phase 2, part 1: the AI changes field values of existing requirements under the write switch, the
permission Ask, a preview for packages, overwrite protection and undo.

## Requirements

### Requirement: Field update tool
The server SHALL offer `polarion_update_fields` in the group Write requirements. It SHALL take a project
and a list of changes, each with a requirement ID, the `updated` value the AI read and an object field ID
→ new value, plus `dryRun` and `previewId`. It SHALL change only requirements of the project's
requirement types and SHALL answer per requirement updated, skipped with reason, or failed with error.

#### Scenario: Single requirement
- **WHEN** the AI changes `status` of XPR-12 from open to done with the `updated` value it read
- **THEN** the server sends one PATCH for XPR-12 and answers "1 updated" with a job ID

#### Scenario: Requirements only
- **WHEN** a change names a test case
- **THEN** it fails with "not a requirement" and nothing is sent for it

### Requirement: Write switch
A project SHALL accept write tools only when its write switch is on; new projects SHALL start with it
off. The switch SHALL be set with `polarion-mcp project write <connection>/<project> on|off` and in the
Manager's Projects view. With the switch off, write tools SHALL be Blocked there and missing from the
tool list when no project allows them.

#### Scenario: Write switch off
- **WHEN** the AI calls `polarion_update_fields` for a project with the switch off
- **THEN** the call is blocked and no request goes to Polarion

#### Scenario: Write switch in the Manager
- **WHEN** the user ticks "Allow the AI to change requirements in this project"
- **THEN** the switch of that project is on and the other projects stay unchanged

### Requirement: Validation before writing
Before any request the server SHALL check every field ID against the writable fields of the
requirement types and every value against the field's data type and allowed values. Required fields
SHALL NOT be emptied. Rich text SHALL take plain text. A call SHALL hold at most `writeLimit` requirements.

#### Scenario: Unknown or read-only field
- **WHEN** a change names the field `colour` or `type`
- **THEN** the call fails with the list of writable fields and nothing is sent

#### Scenario: Value not allowed
- **WHEN** `status` gets the name "Approved" instead of the ID `approved`
- **THEN** the call fails with "use the value ID “approved”"

#### Scenario: Limit per call
- **WHEN** a call holds more requirements than `writeLimit`
- **THEN** it fails with "At most <limit> requirements per call"

### Requirement: Overwrite protection
The server SHALL read each requirement before writing and SHALL skip a requirement whose `updated`
differs from the value the AI passed, with the reason "changed since you read it".

#### Scenario: Changed since read
- **WHEN** someone changed XPR-12 after the AI read it
- **THEN** XPR-12 is skipped and not written

### Requirement: Preview for packages
A call with more than one requirement SHALL default to `dryRun`: it SHALL show per requirement and field
the old and the new value, SHALL change nothing, SHALL need no approval and SHALL return a `previewId`.
Applying more than one requirement SHALL need `dryRun` false and the `previewId` of a preview of exactly
the same changes.

#### Scenario: Package needs a preview
- **WHEN** the AI sends two changes without `dryRun`
- **THEN** the answer is a preview with old and new values and a `previewId`, and nothing is written

#### Scenario: Preview ID does not match
- **WHEN** the AI applies changes with a `previewId` of other changes
- **THEN** the call fails with "previewId does not match these changes"

### Requirement: Approval with the changes
In mode Ask the server SHALL ask after validation with the title "<client> wants to change <n>
requirement(s) in <project>" and every change as item, field, old and new value; Deny SHALL write
nothing and answer "Denied by the user".

#### Scenario: Approval window
- **WHEN** a change of XPR-12 waits for approval
- **THEN** the window lists "XPR-12 · status: open → done"

### Requirement: Write errors
A 403 answer to a write SHALL fail that requirement with "Token has no write access in <project>" and
the remaining requirements SHALL NOT be attempted. Other errors SHALL fail only their requirement.

#### Scenario: Token without write access
- **WHEN** Polarion answers 403 to the first PATCH of a package
- **THEN** the first requirement fails with "Token has no write access in XPR_FW" and the others are "not attempted"

### Requirement: Undo
For every job that changed at least one requirement the server SHALL keep the old values, encrypted with
DPAPI (CurrentUser), in `%LOCALAPPDATA%\PolarionMcpData\changes\` for 30 days. "Undo change" in the
Manager's log and `polarion-mcp undo <job ID>` SHALL show what changes back, ask the user and then set the
old values again – only for requirements that did not change since the job. A job SHALL be undone at most
once; the undo SHALL be logged as tool `undo` with the job ID.

#### Scenario: Undo
- **WHEN** the user undoes the job that set XPR-12 to done
- **THEN** XPR-12 is open again and a second undo of the job is refused

#### Scenario: Undo skips items changed since
- **WHEN** XPR-12 changed after the job
- **THEN** undo leaves XPR-12 alone and names the reason

#### Scenario: Undo data is encrypted
- **WHEN** a job changed the title of XPR-12
- **THEN** the undo file holds the old title only encrypted

### Requirement: End to end over stdio
An integration test SHALL change fields of the simulator over stdio with the write token: preview,
apply with `previewId`, read back the new values, and skip the same changes when sent again.

#### Scenario: Preview and apply over stdio
- **WHEN** the test applies a previewed package to SIMS-1 and SIMS-2
- **THEN** both are updated, the simulator saw only GET and PATCH, and the log holds no value
