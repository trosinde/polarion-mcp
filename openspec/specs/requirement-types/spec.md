# requirement-types Specification

## Purpose
Which work item types count as requirements in each project: detection of types and link roles, the automatic and manual mapping, the `project types` command and the types in the tool schemas.

## Requirements

### Requirement: Type and link role detection

The detection SHALL read, for each offered project, its work item types (ID and name) and link roles
and store them in `connections.json`. It SHALL refresh projects without types or with types older than
24 hours in the background after the start detection, and fully at `connection add`, `connection
test` and `connection set-token`. It SHALL send only GET requests.

#### Scenario: Server start with many projects

- **WHEN** the server starts with 300 offered projects without stored types
- **THEN** the base detection still finishes within its 15 s, the types follow in the background, and
  the server sends `notifications/tools/list_changed` when the stored types change the schemas

#### Scenario: Link roles not detectable

- **WHEN** the instance does not answer the link role request
- **THEN** the project keeps no link roles and `roles` has no list of allowed values

### Requirement: Automatic requirement mapping

The detection SHALL propose as requirement types those types whose ID or name, split into words at
camelCase, `_`, `-` and spaces, has a word `req` or a word starting with `requirement`. It SHALL
recompute only a mapping marked `auto` and SHALL never change a mapping marked `manual`.

#### Scenario: Project-specific names

- **WHEN** project `XPR_FW` has the types `sysReq`, `softwareRequirement`, `changeRequest` and
  `testcase`
- **THEN** the requirement types of `XPR_FW` are `sysReq` and `softwareRequirement`

#### Scenario: Manual mapping kept

- **WHEN** the owner set the requirement types of `XPR_FW` to `spec` and the detection runs again
- **THEN** the requirement types of `XPR_FW` stay `spec`

### Requirement: Project types command

`polarion-mcp project types <connection>/<project>` SHALL show the work item types, link roles,
requirement types and whether the mapping is automatic or manual. `--set <type>,<type>` SHALL set a
manual mapping and SHALL reject types the project does not have. `--auto` SHALL return to the
automatic mapping.

#### Scenario: Set the mapping

- **WHEN** the owner runs `polarion-mcp project types POLARION/XPR_FW --set spec,sysReq`
- **THEN** the requirement types of `XPR_FW` are `spec` and `sysReq`, marked manual, and running
  servers send `notifications/tools/list_changed`

#### Scenario: Unknown type

- **WHEN** the owner runs `--set foo` and `XPR_FW` has no type `foo`
- **THEN** the command fails with "Unknown type “foo” in XPR_FW. Types: …" and nothing changes

### Requirement: Types and roles in schemas

The schema parameters `type` and `roles` SHALL list as allowed values the requirement types and link
roles of all offered projects, unless there are more than 100 values; then they SHALL have no list
and their description SHALL point to `polarion_list_fields`. The tools SHALL check a value against
the called project.

#### Scenario: Two projects

- **WHEN** `XPR_FW` has the requirement type `sysReq` and `LAB` has `labReq`
- **THEN** the `type` parameter allows `labReq` and `sysReq`, and a call for `XPR_FW` with `labReq`
  fails with "Unknown type “labReq” in XPR_FW. Requirement types: sysReq"
