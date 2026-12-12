## ADDED Requirements

### Requirement: Token that may not list projects

When the project list answers HTTP 403, the detection SHALL read the projects named on the connection
one by one and SHALL use the readable ones, and the test report SHALL say "token may not list
projects – only named ones". Without a named project it SHALL fail with "403 The token may not list
projects – name the project: --project <ID>, or paste a project URL (…/polarion/#/project/<ID>)".
When no named project is readable it SHALL fail with "403 No access to project(s) " and the IDs.

#### Scenario: Token may not list projects

- **WHEN** the project list answers 403, the connection names `XPR_FW` and the token can read it
- **THEN** the detection succeeds with `XPR_FW` as the only readable project and the features are
  detected on `XPR_FW`

#### Scenario: No project named

- **WHEN** the project list answers 403 and the connection names no project
- **THEN** nothing is saved and the error is "403 The token may not list projects – name the
  project: --project <ID>, or paste a project URL (…/polarion/#/project/<ID>)"

#### Scenario: Named project not readable

- **WHEN** the project list answers 403 and the only named project `LAB` answers 403
- **THEN** nothing is saved and the error is "403 No access to project(s) LAB"

### Requirement: Ping without the project list

When the token may not list projects, `polarion_ping` SHALL check the server by reading the first
readable named project instead of the project list.

#### Scenario: Ping with named projects

- **WHEN** the token may not list projects and `XPR_FW` is the first readable named project
- **THEN** `polarion_ping` reads `XPR_FW` and reports the state "OK"
