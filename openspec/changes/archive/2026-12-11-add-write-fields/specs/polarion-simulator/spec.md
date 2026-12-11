## MODIFIED Requirements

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

## ADDED Requirements

### Requirement: Simulated write endpoints

With the token "sim-token-write" the simulator SHALL accept `PATCH /projects/{p}/workitems/{id}`
(attributes title, status, priority, description, custom fields; enum values checked; `updated` set to
now), `POST …/linkedworkitems` (known link roles, existing targets, no duplicate) and
`DELETE …/linkedworkitems/{role}/{project}/{id}`.

#### Scenario: Write token changes a work item

- **WHEN** the write token patches the title of SIMS-1
- **THEN** the simulator answers 204 and the next GET returns the new title and a newer `updated`
