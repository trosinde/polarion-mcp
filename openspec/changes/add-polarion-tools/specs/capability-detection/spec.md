## MODIFIED Requirements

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

### Requirement: Probe command

`polarion-mcp.exe probe <short name> [--out <folder>]` SHALL call a fixed list of GET endpoints for
version, projects, work item list with `fields[workitems]=@basic`, the "changed since" query on the
field `updated`, linked work items, incoming links query, field options of `type`, `status` and
`linkedWorkItems`, fields metadata, spaces, documents, document parts and revisions. It SHALL print
one line per endpoint with status, time and the feature it decides, and SHALL write the responses
with names, IDs, URLs and texts replaced by placeholders into the output folder.

#### Scenario: Probe against the company instance

- **WHEN** the owner runs `polarion-mcp.exe probe POLARION --out probe-results`
- **THEN** the console shows one line per endpoint (for example "GET /projects 200 0.3 s → projects")
  and `probe-results` contains anonymised JSON files that hold no real project name, user name, URL
  or work item text

#### Scenario: Probe writes nothing to Polarion

- **WHEN** the probe runs
- **THEN** every request it sends is a GET
