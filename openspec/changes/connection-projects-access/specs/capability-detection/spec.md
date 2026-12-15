## MODIFIED Requirements

### Requirement: Effective rights per project

Each project SHALL carry the effective rights of the token: Read "yes" or "no" from the detection,
Write (field values, new and deleted requirements) and Links (create and delete links) "yes", "no" or
"?" (not tested yet). Read "no" SHALL block every tool for that project. Write and Links SHALL be
learned only from real write calls, never from test writes or field metadata: an accepted write SHALL
set "yes", an answer 403 SHALL set "no", any other result SHALL leave the value unchanged.

#### Scenario: Project lost

- **WHEN** the token can no longer read project `LAB`
- **THEN** `LAB` has Read "no" and every call with `project="LAB"` fails with "No read access to LAB"

#### Scenario: First accepted write

- **WHEN** Write of `PROJ-X` is "?" and Polarion accepts a field update in `PROJ-X`
- **THEN** Write of `PROJ-X` is "yes"

#### Scenario: Write refused

- **WHEN** Polarion answers 403 to a field update in `PROJ-Q`
- **THEN** Write of `PROJ-Q` is "no"

#### Scenario: Other error

- **WHEN** Polarion answers 409 to a field update in `PROJ-X` whose Write is "?"
- **THEN** Write of `PROJ-X` stays "?"

## ADDED Requirements

### Requirement: Learned rights control the tools

Write "no" SHALL remove the write tools for that project and Links "no" the link tools, and running
servers SHALL send `notifications/tools/list_changed`. A new token SHALL reset Write and Links of all
projects of the connection to "?". The audit log SHALL record a changed right with project and new
value only.

#### Scenario: Tools removed after 403

- **WHEN** Write of `PROJ-Q` becomes "no"
- **THEN** the write tools are no longer offered for `PROJ-Q` and the server sends
  `notifications/tools/list_changed`

#### Scenario: Token replaced

- **WHEN** the user replaces the token of `POLARION`
- **THEN** Write and Links of every project of `POLARION` are "?"

### Requirement: Access summary in the Manager

The view "Connections & tokens" SHALL show for the selected connection the column "What this token
can do" with the tiles "Read", "Write" and "Links". A tile SHALL be green "Works" when the right is
"yes" in every visible project, red "Blocked" when it is "no" in every visible project and yellow
"Partly" otherwise, with a count of the projects where it works. A green tile SHALL NOT be clickable.

#### Scenario: All readable

- **WHEN** Read is "yes" in all projects of `POLARION`
- **THEN** the tile "Read" is green "Works" and cannot be clicked

#### Scenario: Partly

- **WHEN** Write is "yes" in 3 of 5 projects
- **THEN** the tile "Write" is yellow "Partly" with "3 of 5 projects"

#### Scenario: History and legend

- **WHEN** the history feature is not available
- **THEN** below the tiles the view shows "History – not offered by Polarion", and a footnote explains the colors

### Requirement: Access drill-down in the Manager

Clicking a yellow or red tile SHALL filter the project table to the projects where that right is not
"yes", show "Only projects where <right> does not work" with "Show all", and give each project its
reason: "?" → "Not tested yet – the first change shows it.", "no" → "Polarion refused it (403). Ask
the Polarion admin.", write switch off → "Write switch is off – switch it on under Projects & fields."

#### Scenario: Drill down into write

- **WHEN** Write is "yes" in `PROJ-X`, "?" in `PROJ-Y` and "no" in `PROJ-Q`, and the user clicks the
  tile "Write"
- **THEN** the table shows only `PROJ-Y` with "Not tested yet – the first change shows it." and
  `PROJ-Q` with "Polarion refused it (403). Ask the Polarion admin."

#### Scenario: Back to all projects

- **WHEN** the table is filtered and the user clicks "Show all"
- **THEN** all projects of the connection are shown again
