# requirement-tools Specification

## Purpose
The phase 1 read tools: document list, field list, requirement IDs with cursor, requirements with chosen fields and links, each answer compact and inside the response budget, GET only.

## Requirements

### Requirement: Document list

`polarion_list_documents` SHALL return the documents (LiveDocs) of a project with space, document ID
and title. The tool SHALL be listed only where a connection offers the feature "document list".

#### Scenario: Documents of a project

- **WHEN** the AI calls `polarion_list_documents` with `project` `XPR_FW`
- **THEN** the answer lists each document as space, ID and title, with the total

#### Scenario: Instance without document list

- **WHEN** no connection offers "document list"
- **THEN** `polarion_list_documents` is missing from `tools/list` and the parameter `document` is
  missing from `polarion_list_requirement_ids`

### Requirement: Field list

`polarion_list_fields` SHALL return, for a requirement type of a project (default: the first mapped
type), each field with ID, name, data type, standard or custom, allowed values for choice fields and
required yes/no/"?". It SHALL also return the project's requirement types and link roles. It SHALL
name its source: "fields metadata" or "sample of N requirements".

#### Scenario: Instance with fields metadata

- **WHEN** the connection offers "fields metadata"
- **THEN** the field list comes from the metadata with required yes/no and the source "fields
  metadata"

#### Scenario: Instance without fields metadata

- **WHEN** the connection does not offer "fields metadata"
- **THEN** the field list is derived from up to 20 requirements of the type, required is "?", and
  the source is "sample of N requirements"

### Requirement: Requirement ID list

`polarion_list_requirement_ids` SHALL return only requirement IDs plus the total and SHALL page with
an opaque cursor. Filters: `document`, `type`, `status`, `query` (Polarion query syntax) and
`changedSince` (date). A cursor SHALL only be valid for the same project and filters.

#### Scenario: First and next page

- **WHEN** project `XPR_FW` has 2500 requirements and the AI calls without cursor, then with the
  returned `nextCursor`
- **THEN** the first answer holds the first page of IDs, `total` 2500, `more` true and a
  `nextCursor`, and the second answer continues with the next page

#### Scenario: Changed since

- **WHEN** the AI passes `changedSince` `2026-10-01`
- **THEN** only requirements updated on or after 1 October 2026 are returned

#### Scenario: Cursor of another query

- **WHEN** the AI passes a cursor together with a different `status` filter
- **THEN** the tool fails with "Cursor does not match this query – start again without cursor"

### Requirement: Reading requirements

`polarion_get_requirements` SHALL read up to 200 IDs per call and return per ID exactly the chosen
fields. Without `fields` it SHALL return title, type, status and updated; `all` SHALL return every
field including the description. Fields of type HTML SHALL be returned as plain text.

#### Scenario: Chosen fields

- **WHEN** the AI asks for `XPR-12` and `XPR-40` with `fields` `["status","priority"]`
- **THEN** each item contains only `id`, `status` and `priority`; empty fields are left out

#### Scenario: Unknown field

- **WHEN** the AI asks for the field `colour` that the type does not have
- **THEN** the tool fails with "Unknown field “colour”. Fields: …" listing the valid field IDs and
  nothing is read

#### Scenario: Too many IDs

- **WHEN** the AI passes 201 IDs
- **THEN** the tool fails with "At most 200 IDs per call"

#### Scenario: Description as text

- **WHEN** a description contains `<p>Shall <b>stop</b></p><ul><li>within 2 s</li></ul>`
- **THEN** the answer contains "Shall stop" and "- within 2 s" without HTML tags

#### Scenario: Instance without bulk read

- **WHEN** the connection does not offer "bulk read"
- **THEN** the server reads the IDs one by one with at most 4 parallel calls and returns the same
  answer

### Requirement: Requirements only

The requirement tools SHALL return only work items whose type is a requirement type of the project.
An explicit `type` SHALL be one of them. IDs that are not requirements or do not exist SHALL be named
in `notes`. Without requirement types for a project, every requirement tool SHALL fail with "No
requirement types set for <project>. Work item types: <types>. Set them with: polarion-mcp project
types <connection>/<project> --set <types>".

#### Scenario: Test case ID asked as requirement

- **WHEN** the AI asks `polarion_get_requirements` for `XPR-900`, a test case
- **THEN** `XPR-900` is not returned and `notes` says "XPR-900: not a requirement"

#### Scenario: Type that is not a requirement type

- **WHEN** the AI passes `type` `testcase` for `XPR_FW`
- **THEN** the tool fails with "Unknown type “testcase” in XPR_FW. Requirement types: …"

### Requirement: Links

`polarion_get_links` SHALL return per ID the linked work items with link role, direction (`out` or
`in`), ID, type and title, filterable by `roles` and `direction` (default both). Link targets in
projects that are hidden, not readable or unknown, or that answer 403, SHALL be left out and counted
in `notes` per project. Targets of other work item types SHALL be returned with ID, type and title
only.

#### Scenario: Requirement linked to a test case

- **WHEN** `XPR-12` has the link "verifies" from test case `XPR-900`
- **THEN** the answer for `XPR-12` contains `XPR-900` with role "verifies", direction `in`, its type
  and title

#### Scenario: Target without read access

- **WHEN** `XPR-12` links to three work items in project `SEC` that the token cannot read
- **THEN** these links are left out and `notes` says "SEC: no read access – 3 links left out"

#### Scenario: Incoming links not supported

- **WHEN** the instance rejects the query for incoming links
- **THEN** the answer contains the outgoing links and `notes` says "incoming links not supported by
  this instance"

### Requirement: Response format and budget

Every answer of the requirement tools SHALL be compact JSON with a one-line `summary`, `total`,
`more` and the items, without empty fields, and SHALL stay within the response budget of
`settings.json`. When the next item would exceed the budget, list tools SHALL stop with `more` true
and a `nextCursor`, and package tools SHALL return the unread IDs in `remainingIds`.

#### Scenario: Package larger than the budget

- **WHEN** 200 requirements with long descriptions exceed 60 000 characters
- **THEN** the answer holds the requirements that fit, `more` true and the rest in `remainingIds`

#### Scenario: Single item larger than the budget

- **WHEN** one description alone is longer than the budget
- **THEN** the description is cut with "… [truncated]" and `notes` names the item

### Requirement: Read tools send only GET

The read tools SHALL send only GET requests to Polarion. A test SHALL check every request of every
read tool.

#### Scenario: All read tools against the fake

- **WHEN** each read tool runs against the fake Polarion with all its parameters
- **THEN** every recorded request has the method GET
