# capability-detection Specification

## Purpose
The server detects with GET calls what each Polarion instance and token support (REST API, page limit, features, readable projects) and offers only the tools that work there; the probe command collects anonymised evidence.

## Requirements

### Requirement: Detection runs without configuration

The server SHALL detect per connection, with harmless GET calls only, at connection test, after a
token change and at every server start: whether the REST API answers, the Polarion version if the
instance reports it, the page size limit, the readable projects, and the features "bulk read",
"changed since filter", "links", "field list", "document list", "fields metadata" and "history".
Setting up a connection SHALL need only URL and token.

#### Scenario: Fresh connection

- **WHEN** a connection is added with URL and token against an instance that offers the REST API
- **THEN** the stored detection result lists interface "REST API v1", the page size limit, the
  readable projects and a yes/no per feature

#### Scenario: REST API not available

- **WHEN** `<server URL>/rest/v1/projects` answers 404 or a non-JSON page
- **THEN** the connection test reports "Polarion REST API not available on this server" and the
  connection offers no tools except `polarion_ping`

#### Scenario: Instance before Polarion 2512

- **WHEN** the fields metadata request answers 404
- **THEN** "fields metadata" is "no" and `polarion_list_fields` stays listed with the sample source

### Requirement: Detection result controls the tools

A tool whose feature no connection offers SHALL be missing from `tools/list`; a parameter whose
feature is missing SHALL be missing from the schema. With several connections, the tool description
SHALL name the connections where it is not available. A call against a connection without the feature
SHALL fail with "Not supported by <connection>: <feature>" and SHALL NOT reach Polarion.

#### Scenario: History not offered

- **WHEN** no connection offers "history"
- **THEN** a tool that needs history is not listed

#### Scenario: Detection result changes

- **WHEN** the detection at a later start finds a feature that was missing before
- **THEN** the server sends `notifications/tools/list_changed` and lists the tool

### Requirement: Project discovery

Every project the token can read SHALL appear automatically with default settings: visible, write
switch off, no permission overrides. Settings of known projects SHALL never be overwritten by a later
detection. A project that is no longer readable SHALL stay in the configuration marked "no access" and
SHALL be offered to no tool.

#### Scenario: New project appears

- **WHEN** the token gains read access to project `LAB` and the server starts
- **THEN** `LAB` is visible with write switch off and is listed in the instructions

#### Scenario: Settings kept

- **WHEN** project `XPR_FW` was set to not visible and the detection runs again
- **THEN** `XPR_FW` stays not visible

### Requirement: Effective rights per project

Each project SHALL carry the effective rights of the token: Read "yes" or "no" from the detection,
Write "?" (unknown) until phase 2 can test it. Read "no" SHALL block every tool for that project.

#### Scenario: Project lost

- **WHEN** the token can no longer read project `LAB`
- **THEN** `LAB` has Read "no" and every call with `project="LAB"` fails with "No read access to LAB"

### Requirement: Probe command

`polarion-mcp.exe probe <short name> [--out <folder>]` SHALL call a fixed list of GET endpoints that
covers every endpoint the detection and the tools depend on. It SHALL print one line per endpoint with
status, time and the feature it decides, and SHALL write the responses with names, IDs, URLs and texts
replaced by placeholders into the output folder.

#### Scenario: Endpoints covered

- **WHEN** the probe runs against an instance with projects, work items and documents
- **THEN** it calls version, projects, the work item list with `fields[workitems]=@basic`, the
  "changed since" query on `updated`, linked work items, the incoming links query, the field options
  of `type`, `status` and `linkedWorkItems`, fields metadata, the document list of the project,
  the documents of the default space, document parts and revisions

#### Scenario: Probe against the company instance

- **WHEN** the owner runs `polarion-mcp.exe probe POLARION --out probe-results`
- **THEN** the console shows one line per endpoint (for example "GET /projects 200 0.3 s → projects")
  and `probe-results` contains anonymised JSON files that hold no real project name, user name, URL
  or work item text

#### Scenario: Probe writes nothing to Polarion

- **WHEN** the probe runs
- **THEN** every request it sends is a GET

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
