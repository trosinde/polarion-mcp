# polarion-simulator Specification

## Purpose
A simulated Polarion REST API for development and tests. With it, the server and its tools are tested
end to end without a real Polarion, with large projects, instance variants and faults on demand.

## Requirements

### Requirement: Simulated read endpoints

The simulator SHALL serve, below `<base URL>/rest/v1`, the endpoints the server reads in phase 1, as
JSON:API documents with the same sparse fieldsets, Lucene `query` subset, paging and error bodies
the server relies on.

The endpoints are:

- REST root;
- projects and project;
- the work item list and single work items;
- linked work items;
- `getAvailableOptions`;
- `getFieldsMetadata`;
- work item types and link roles;
- spaces, documents and document parts.

#### Scenario: Work item list with fields and paging

- **WHEN** the server calls `/projects/SIM_MEDIUM/workitems?fields[workitems]=title,status&page[size]=100&page[number]=3`
- **THEN** the simulator answers 200 with work items 201 to 300 of the project
- **AND** each work item carries only `title` and `status` as attributes
- **AND** `meta.totalCount` is the number of matching work items

#### Scenario: Query by ID and type

- **WHEN** the query is `type:(sysReq softwareRequirement) AND id:(SIMM-1 SIMM-2)`
- **THEN** only work items that match both terms are returned

#### Scenario: Unknown path

- **WHEN** the server calls a path the simulator does not serve
- **THEN** the simulator answers 404 with a JSON:API error body

#### Scenario: Only GET

- **WHEN** a client with "sim-token-read" or "sim-token-restricted" sends PATCH to a work item or POST/DELETE to its links
- **THEN** the simulator answers 403 and changes no data

#### Scenario: Unsupported change

- **WHEN** a client sends POST, PATCH or DELETE to any other path below `/rest/v1`
- **THEN** the simulator answers 405

### Requirement: HTTPS on the loopback interface

The simulator SHALL listen only on `127.0.0.1` and only over HTTPS. It SHALL use the ASP.NET Core
development certificate. It SHALL choose a free port unless a port is given, and it SHALL report its
base URL at start.

#### Scenario: Start with a free port

- **WHEN** the simulator starts without a port
- **THEN** it listens on a free port of `127.0.0.1` over HTTPS
- **AND** it writes "Polarion simulator listening on https://127.0.0.1:<port>/polarion" to stdout

### Requirement: Token check

The simulator SHALL accept only the configured simulator tokens in `Authorization: Bearer <token>`
and answer 401 with a JSON:API error body to any other token, to a missing header and to the token
of the "expired token" variant.

#### Scenario: Wrong token

- **WHEN** a request carries an unknown token
- **THEN** the simulator answers 401

#### Scenario: Token without access to one project

- **WHEN** the token "sim-token-restricted" reads `SIM_HIDDEN`
- **THEN** the simulator answers 403
- **AND** the project list of that token does not contain `SIM_HIDDEN`

### Requirement: Seeded test data

The simulator SHALL generate its data from a fixed seed, so every run sees the same data. The data
SHALL contain:

- the projects `SIM_SMALL` (50 requirements), `SIM_MEDIUM` (2000), `SIM_LARGE` (10 000) and `SIM_HIDDEN`;
- requirement types with project-specific names, and other work item types;
- documents in more than one space;
- standard and custom fields, HTML descriptions;
- links, including cycles, links across projects and links to deleted work items.

#### Scenario: Same data on every run

- **WHEN** the simulator is started twice with the same seed
- **THEN** both runs answer the same request with the same body

#### Scenario: Project-specific requirement types

- **WHEN** the work item types of `SIM_SMALL` and `SIM_MEDIUM` are read
- **THEN** `SIM_SMALL` has the requirement types `sysReq` and `softwareRequirement`
- **AND** `SIM_MEDIUM` has the requirement type `customerRequirement`
- **AND** both have the types `testCase` and `changeRequest`, which are not requirements

#### Scenario: Link to a deleted work item

- **WHEN** the linked work items of a requirement with a link to a deleted work item are read
- **THEN** the link is listed and reading its target answers 404

#### Scenario: Link cycle

- **WHEN** the links of requirement A are followed
- **THEN** a chain A → B → C → A exists in `SIM_SMALL`

### Requirement: Instance variants

The simulator SHALL offer variants that are set at start. Each variant SHALL change only the
behaviour named here:

- `version` (`2512`, the default, or `2410`): `2410` answers 404 to `getFieldsMetadata`;
- `bulkRead` (on/off): with off, a query with more than one ID answers 400;
- `documentList` (on/off): with off, the spaces and documents endpoints answer 404;
- `expiredToken` (off/on): with on, every token answers 401.

#### Scenario: Instance before Polarion 2512

- **WHEN** the simulator runs with version `2410`
- **THEN** `getFieldsMetadata` answers 404 and every other endpoint answers as with `2512`

#### Scenario: Bulk read off

- **WHEN** the simulator runs with bulk read off
- **AND** a query names two IDs
- **THEN** the simulator answers 400

### Requirement: Control endpoint

The simulator SHALL offer a control endpoint below `/_sim` that answers only requests carrying the
control key given at start; without one, the simulator picks a random key and reports it at start.
Through it a test SHALL set and reset faults and read the requests received.

#### Scenario: Missing control key

- **WHEN** a request to `/_sim` carries no or a wrong control key
- **THEN** the simulator answers 403 and changes nothing

#### Scenario: Request log

- **WHEN** a test reads the request log after a tool call
- **THEN** it gets method, path and query of every request since the last reset, without the
  `Authorization` header

### Requirement: Faults on demand

The simulator SHALL apply a fault set through the control endpoint to the given number of requests
whose path matches the given pattern. The effect SHALL be one of: an HTTP status (401, 403, 404, 429,
500, 503), optionally with `Retry-After`; a delay; or a dropped connection.

#### Scenario: 429 once with Retry-After

- **WHEN** a test sets status 429 with `Retry-After: 1` for the next request to `/projects/SIM_SMALL/workitems`
- **THEN** the first such request answers 429 with that header
- **AND** the next one answers normally

#### Scenario: Slow answer

- **WHEN** a test sets a delay of 35 seconds for one request
- **THEN** the simulator answers that request no earlier than 35 seconds after it arrived

#### Scenario: Dropped connection

- **WHEN** a test sets a dropped connection for one request
- **THEN** the simulator closes the connection without an HTTP answer

### Requirement: Standalone start

The simulator SHALL start as its own process with
`dotnet run --project tests/PolarionSimulator -- [--port <n>] [--seed <n>] [--variant <name>=<value>]`,
so the server can be tried by hand against it.

#### Scenario: Try the server by hand

- **WHEN** a developer starts the simulator with `--port 8443`
- **AND** the developer adds a connection to `https://127.0.0.1:8443/polarion` with the token
  "sim-token-read"
- **THEN** `polarion-mcp connection test` reports success and lists the simulator projects
  readable with that token

### Requirement: Simulated write endpoints

With the token "sim-token-write" the simulator SHALL accept `PATCH /projects/{p}/workitems/{id}`
(attributes title, status, priority, description, custom fields; enum values checked; `updated` set to
now), `POST …/linkedworkitems` (known link roles, existing targets, no duplicate) and
`DELETE …/linkedworkitems/{role}/{project}/{id}`.

#### Scenario: Write token changes a work item

- **WHEN** the write token patches the title of SIMS-1
- **THEN** the simulator answers 204 and the next GET returns the new title and a newer `updated`
