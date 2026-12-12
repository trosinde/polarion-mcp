## ADDED Requirements

### Requirement: URL normalization

The connection URL SHALL be normalized to the Polarion context path: query and fragment SHALL be
dropped, the path SHALL end after the first `polarion` segment or before a `rest` segment, an empty
path SHALL become `/polarion`, and any other path SHALL be kept. A URL with a user name SHALL be
rejected with "The URL must not contain a user name".

#### Scenario: Pasted browser address

- **WHEN** a connection is added with `https://polarion.example.local`,
  `https://polarion.example.local/polarion/#/project/PROJ-X/home` or
  `https://polarion.example.local/polarion/rest/v1/projects`
- **THEN** the URL is stored as `https://polarion.example.local/polarion` and the REST calls go to
  `https://polarion.example.local/polarion/rest/v1`

#### Scenario: Custom context path kept

- **WHEN** a connection is added with `https://polarion.example.local/custom/polarion/#/home`
- **THEN** the URL is stored as `https://polarion.example.local/custom/polarion`

### Requirement: Named projects

`connection add` SHALL accept the repeatable option `--project <ID>`, and `connection add-project
<short name> <project ID>` SHALL add one project to a connection. Both SHALL accept a project ID or
a project URL; a project in the `--url` value SHALL count as named. All projects of one server SHALL
share one connection. `add-project` SHALL run the connection test and keep the project only when the
token can read it.

#### Scenario: Several named projects

- **WHEN** the user runs `connection add POLARION --url https://polarion.example.local/polarion/#/project/PROJ-X/home --project PROJ-Y`
  with a token that may not list projects
- **THEN** one connection `POLARION` is saved with the readable projects `PROJ-X` and `PROJ-Y`

#### Scenario: Add a project

- **WHEN** the user runs `connection add-project POLARION PROJ-Z` and the token can read `PROJ-Z`
- **THEN** `PROJ-Z` is added to `POLARION` and the command prints "Project PROJ-Z added to POLARION."

#### Scenario: Unreadable project not kept

- **WHEN** the user runs `connection add-project POLARION NOPE` and the token cannot read `NOPE`
- **THEN** the command reports "Project “NOPE” is not readable with this token" and `NOPE` is not
  stored

### Requirement: Named projects in the Manager

The Manager view "Connections & tokens" SHALL offer the field "Project ID or project URL (only if
the token may not list projects)". "Test and save" SHALL pass it as a named project for a new
connection; the button "Add project" SHALL add it to the selected connection with the same rules as
`connection add-project`.

#### Scenario: Restricted token in the Manager

- **WHEN** the user saves a new connection whose token may not list projects with the project
  `PROJ-X` in the field, then types `PROJ-Y` and clicks "Add project"
- **THEN** the connection is saved with `PROJ-X`, the view shows "Project PROJ-Y added to
  POLARION." and the connection has both projects
