# connections Specification

## Purpose
Polarion connections (short name, HTTPS URL, token) are stored per Windows user; tokens are DPAPI-encrypted, set from stdin only, tested before saving and shown with an expiry status.

## Requirements

### Requirement: Connection definition

A connection SHALL consist of a short name, a Polarion server URL (HTTPS), one token, an optional
token expiry date and a reminder lead time (default 14 days). The short name SHALL be unique
(case-insensitive), have 2 to 16 characters from letters, digits, `-` and `_`, start with a letter
and be stored in capitals.

#### Scenario: Short name stored in capitals

- **WHEN** a connection is added with short name `polarion`
- **THEN** it is stored as `POLARION`

#### Scenario: Duplicate short name

- **WHEN** a second connection with short name `POLARION` is added
- **THEN** adding is rejected with "Short name “POLARION” is already in use"

#### Scenario: Plain HTTP rejected

- **WHEN** a connection is added with `http://polarion.example.local/polarion`
- **THEN** adding is rejected with "Only HTTPS URLs are allowed"

### Requirement: Per-user storage

Connections and project settings SHALL be stored in `connections.json` under
`%LOCALAPPDATA%\PolarionMcpData\` (overridable with the environment variable `POLARIONMCP_DATA` for
tests and manual runs). Writes SHALL be atomic. No file SHALL be written outside the user profile and
no admin rights SHALL be required.

#### Scenario: Fresh profile

- **WHEN** the server runs for the first time
- **THEN** `%LOCALAPPDATA%\PolarionMcpData\` is created with normal user rights

#### Scenario: Interrupted write

- **WHEN** the process ends while `connections.json` is written
- **THEN** the previous complete file is still readable

### Requirement: Token protection

Tokens SHALL be stored only encrypted with Windows DPAPI (CurrentUser), one file per connection
under `secrets\`. `connections.json`, logs, tool results and client configurations SHALL never
contain a token. A stored token SHALL NOT be displayable; it can only be replaced.

#### Scenario: Token not in plain text

- **WHEN** a connection with a token is saved
- **THEN** no file under the data folder contains the token in plain text

#### Scenario: Other Windows user

- **WHEN** the encrypted token is copied to another Windows account
- **THEN** it cannot be decrypted there and the connection reports "Token not readable – please
  replace it"

### Requirement: Connection command

`polarion-mcp.exe connection` SHALL offer `add <short name> --url <url> [--expires <date>]`,
`set-token <short name> [--expires <date>]`, `remove <short name>`, `list` and `test <short name>`.
`add` and `set-token` SHALL read the token from stdin (no echo when stdin is a console) and SHALL
reject a token given as an argument. `add` SHALL run the connection test before saving and save only
when the server is reachable and the token is accepted.

#### Scenario: Token from stdin

- **WHEN** the user runs `connection add POLARION --url https://polarion.example.local/polarion` and
  types the token
- **THEN** the connection is tested, saved, and `connection list` shows it without the token

#### Scenario: Token as argument rejected

- **WHEN** the user runs `connection add POLARION --url … --token abc`
- **THEN** the command fails with "Do not pass the token as an argument – it is read from stdin" and
  saves nothing

#### Scenario: Wrong token

- **WHEN** the test during `add` gets HTTP 401
- **THEN** nothing is saved and the command reports "401 Token expired or invalid"

### Requirement: Token expiry status

Each connection SHALL have an expiry status: green when more than the lead time remains, yellow
("expires in N days") within the lead time, red ("expired") after the expiry date or after a 401 from
the last call or test, grey ("expiry unknown") without expiry date.

#### Scenario: Expiring soon

- **WHEN** the token expires in 4 days and the lead time is 14 days
- **THEN** the status is yellow with "expires in 4 days"

#### Scenario: 401 marks red

- **WHEN** a tool call gets HTTP 401 from Polarion
- **THEN** the connection status becomes red until the token is replaced or a test succeeds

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
