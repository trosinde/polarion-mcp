# tool-permissions Specification

## Purpose
The user decides per group, tool, connection and project whether a tool is allowed, needs approval or is blocked; the effective mode also honours visibility, the write switch and the token's rights.

## Requirements

### Requirement: Permission modes

Modes "Allowed", "Ask" and "Blocked" SHALL be settable on group, tool, connection and project level;
on connection and project level per group or per tool. The deepest level with a mode SHALL apply, in
this order: project+tool, project+group, connection+tool, connection+group, tool, group, default.

#### Scenario: Project overrides tool

- **WHEN** `polarion_get_requirements` is "Allowed" and project `XPR_FW` sets "Ask" for it
- **THEN** the tool asks for approval in `XPR_FW` and runs without approval in `LAB`

### Requirement: Groups and safe defaults

The groups SHALL be System (`polarion_list_projects`, `polarion_ping`; always "Allowed", not
configurable), Read structure, Read requirements, Read history (all "Allowed" by default) and Write
requirements ("Ask" by default). A group missing in a saved permission file SHALL get its default.
New projects SHALL start with the write switch off.

#### Scenario: Fresh install

- **WHEN** no permission file exists
- **THEN** read groups are "Allowed" and the group Write requirements is "Ask"

#### Scenario: System not configurable

- **WHEN** the permission file sets "Blocked" for `polarion_ping`
- **THEN** the setting is ignored, `polarion_ping` stays available, and a warning is logged

### Requirement: Effective mode

The effective mode of a call SHALL be the most restrictive of: the mode from the hierarchy, the
project write switch (off blocks write tools), the effective rights (Read "no" blocks all tools,
Write "no" blocks write tools; "?" does not restrict) and the visibility (not visible rejects with
"No access to <project>"). Order: Blocked > Ask > Allowed. A mode can restrict the token's rights,
never extend them.

#### Scenario: Write switch off

- **WHEN** a write tool is "Allowed" but project `XPR_FW` has its write switch off
- **THEN** the call is rejected with "Blocked for XPR_FW" and nothing is sent to Polarion

#### Scenario: Not visible

- **WHEN** project `LAB` is not visible and a tool is called with `project="LAB"`
- **THEN** the call is rejected with "No access to LAB"

### Requirement: Filtered tool listing

`tools/list` SHALL omit tools that are "Blocked" for every visible project. A tool blocked only in
some projects SHALL name those projects in its description. Every change of permissions SHALL trigger
`notifications/tools/list_changed`.

#### Scenario: Group blocked everywhere

- **WHEN** the group Read structure is "Blocked"
- **THEN** its tools are absent from `tools/list`

### Requirement: Blocked call handling

A call to a tool that is "Blocked" for the selected project SHALL fail with "Tool blocked", be logged
with result "blocked" and send nothing to Polarion.

#### Scenario: Unlisted tool called by name

- **WHEN** a client calls a tool that is blocked everywhere
- **THEN** the result is the error "Tool blocked" and an audit record with result "blocked" exists
