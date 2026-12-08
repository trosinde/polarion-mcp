# Proposal: add-polarion-tools

## Why

Change 1 built the foundation: connections, REST adapter, capability detection, guardrails, and the
two System tools. The AI still cannot read a single requirement. Change 2 of the concept
(`docs/konzept/polarion-mcp-konzept.md`, "Polarion-spezifischer Funktionsumfang" and "Umgang mit
grossen Datenmengen") adds the phase 1 read tools. They work in stages, as in the Azure DevOps web
API: first only IDs, then chosen fields and links as packages, every answer small and targeted.
Requirement types have project-specific names in Polarion (for example `sysReq`,
`softwareRequirement`). The tools therefore need to know, per project, which work item types count as
requirements.

## What Changes

- **Read tools** (groups Read structure and Read requirements, default Allowed):
  - `polarion_list_documents`: the documents (LiveDocs) of a project with space, ID and title.
  - `polarion_list_fields`: the fields of a requirement type with ID, name, data type, standard or
    custom, allowed values and required flag. It also lists the project's requirement types and link
    roles.
  - `polarion_list_requirement_ids`: only IDs plus the total, page by page with a cursor. Filters:
    document, type, status, Polarion query, and `changedSince` (only where the instance supports it).
  - `polarion_get_requirements`: up to 200 IDs per call with exactly the chosen fields. The default
    is title, type, status and updated; `all` returns every field. Descriptions come as plain text,
    and unknown field IDs fail with the list of valid fields.
  - `polarion_get_links`: per ID, the linked work items with link role, direction, ID, type and
    title. Link targets in projects without read access are left out and named in `notes`.
- **Requirements only:** the tools return only work items of the project's requirement types; an
  explicit `type` must be one of them. Other work items (test cases, defects) appear only as link
  targets in `polarion_get_links`, with ID, type and title.
- **Requirement types per project:** the detection reads each offered project's work item types and
  link roles. It proposes the requirement types automatically: a type ID or name with a word "req" or
  starting with "requirement". The mapping is stored per project in `connections.json`, can be changed
  with `polarion-mcp project types <CONNECTION/PROJECT>`, and later in the Manager (Change 4). A
  changed mapping is never overwritten by the detection. The types and roles appear as allowed values
  in the tool schemas and in the server instructions.
- **Response rules:** compact JSON with a one-line summary. Each answer has a total and a "more"
  flag, carries no empty fields, and stays within a size budget. The budget defaults to 60 000
  characters and is set in the new `settings.json` (the Manager gets a control for it in Change 4).
- **Capability detection:** new features "document list" and "fields metadata". Polarion 2512 and
  later offer `getFieldsMetadata`; older instances get a field list derived from sample requirements.
  Without "bulk read", the server reads the requirements one by one internally. The probe gets the
  endpoints that settle these paths at the company instance.
- **Approval summary** with the number of items, as the approval-flow spec already requires (for
  example "Claude Code wants to read 200 requirements in XPR_FW").
- `polarion_get_history` stays postponed (concept, path C) and stays unlisted.

## Capabilities

### New Capabilities

- `requirement-tools`: the phase 1 read tools, their inputs and outputs, paging with cursor, field
  selection and validation, HTML as text, size budget, link targets without read access.
- `requirement-types`: detection of work item types and link roles per project, the automatic and
  manual mapping of requirement types, the `project types` command, the types in schemas.
- `server-settings`: the per-user `settings.json` (response budget), defaults and validation.

### Modified Capabilities

- `capability-detection`: the detected features gain "document list" and "fields metadata", and the
  detection runs the per-project type and link role detection. The probe covers the new endpoints.
- `mcp-server`: the server instructions name the requirement types per project.

## Impact

- Code:
  - `src/PolarionMcp.Core/Tools`: handlers for five tools; a cursor, a response builder with budget,
    and an HTML-to-text converter written in-house (no new package).
  - `src/PolarionMcp.Core/Detection`: type and role detection, the new features, the probe steps.
  - `src/PolarionMcp.Core/Connections`: per-project fields for types, roles and the mapping.
  - New `src/PolarionMcp.Core/Settings`.
  - `src/PolarionMcp.Server`: the `project` command.
- Data: `connections.json` gets new optional project fields; old files stay readable. New file
  `settings.json`.
- No new NuGet packages. Read code stays GET-only.
- Tests run against the in-process fake. The contract tests with recorded responses and the simulator
  follow in Change 3.
- The endpoint paths for documents, fields metadata and link roles are assumptions from the Siemens
  docs. The probe in task 8.3 of Change 1 confirms them at the company instance.
