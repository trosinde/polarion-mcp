## MODIFIED Requirements

### Requirement: Named projects in the Manager

The Manager view "Connections & tokens" SHALL offer the field "Project ID or Polarion address" and
the button "Add project". For a new connection, "Test and save" SHALL pass the field as a named
project; for a saved connection, "Add project" SHALL add it with the same rules as
`connection add-project` and empty the field. A result line SHALL show "Project <ID> added to
<connection>." or the reason the project was not added.

#### Scenario: Restricted token in the Manager

- **WHEN** the user saves a new connection whose token may not list projects with the project
  `PROJ-X` in the field, then types `PROJ-Y` and clicks "Add project"
- **THEN** the connection is saved with `PROJ-X`, the view shows "Project PROJ-Y added to
  POLARION." and the connection has both projects

#### Scenario: Project URL pasted

- **WHEN** the user pastes `https://polarion.example.local/polarion/#/project/PROJ-Z/home` into the
  field of the saved connection `POLARION` and clicks "Add project"
- **THEN** `PROJ-Z` is added and the field is empty again

#### Scenario: Unreadable project in the Manager

- **WHEN** the user adds `NOPE` and the token cannot read it
- **THEN** the result line shows "Project “NOPE” is not readable with this token", the table does
  not change and nothing is stored

## ADDED Requirements

### Requirement: Projects of a connection in the Manager

The connection list SHALL show the projects of each connection below its short name and host, each
with the marks "R" and "W" in the colors of "Effective rights per project". The connection data
SHALL contain the section "Projects (N)" with a table "ID", "Name", "R", "W", "L" and a remove button
per row. The button "Add project" SHALL be fully visible at the minimum window size. A token that may
not list projects SHALL get a hint in the section.

#### Scenario: Projects listed

- **WHEN** the connection `POLARION` has the projects `PROJ-X` and `PROJ-Y`
- **THEN** both appear in the table and below `POLARION` in the connection list

#### Scenario: Hint for a restricted token

- **WHEN** the token of `POLARION` may not list projects
- **THEN** the section "Projects (2)" shows "This token may not list projects. Add each project by
  its ID or paste its Polarion address."

#### Scenario: Narrow window

- **WHEN** the Manager window has its minimum size and a saved connection is selected
- **THEN** the button "Add project" is fully visible

### Requirement: Remove a project

`connection remove-project <short name> <project ID>` and the remove button of a project row in the
Manager SHALL remove the project and its settings from the connection. The Manager SHALL ask
"Remove <ID> from <connection>? Its settings are lost." first. Running servers SHALL send
`notifications/tools/list_changed`. Removing the last project of a connection whose token may not
list projects SHALL be refused with "A connection needs at least one project when the token may not
list projects".

#### Scenario: Remove in the Manager

- **WHEN** the user clicks the remove button of `PROJ-Y` and confirms
- **THEN** `PROJ-Y` disappears from the table and the connection list and no tool offers it

#### Scenario: Last project kept

- **WHEN** the token may not list projects and the user removes the only project `PROJ-X`
- **THEN** the removal is refused with "A connection needs at least one project when the token may
  not list projects"

### Requirement: Discover projects

The Manager SHALL offer the button "Discover projects" for a saved connection. It SHALL run the
connection test and add every project the token can list with the defaults of "Project discovery".
When the last test found that the token may not list projects, the button SHALL be disabled and the
view SHALL show "Polarion refused the project list (403), so projects are added by hand."

#### Scenario: Token may list projects

- **WHEN** the token may list projects and the user clicks "Discover projects"
- **THEN** every readable project appears in the table with write switch off

#### Scenario: Token may not list projects

- **WHEN** the last test of `POLARION` got 403 on the project list
- **THEN** "Discover projects" is disabled and the explanation is shown
