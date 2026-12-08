# Tasks: add-polarion-tools

## 1. Settings and test fake

- [x] 1.1 `settings.json` with `responseBudgetChars` (`SettingsStore`, mtime cache, range check, stderr warning). Verify: `ServerSettingsTests` (no file → 60 000, 500 → default and warning text, change applies on the next call).
- [x] 1.2 Extend `FakePolarion`:
  - work item types with `type` options and link roles;
  - spaces, documents and document parts;
  - fields metadata on and off;
  - `@all` fields with HTML descriptions;
  - outgoing links as `linkedWorkItems` relationships and incoming links by query;
  - a switch to refuse bulk queries;
  - a project that answers 403.

  Verify: the existing 125 tests stay green.

## 2. Requirement types

- [x] 2.1 Project fields `workItemTypes`, `linkRoles`, `requirementTypes`, `requirementTypesSource`, `typesDetectedAt`; old files load unchanged. Verify: `ConnectionStoreTests` (Change 1 file without the fields loads and saves).
- [x] 2.2 Word-based automatic mapping (design D1). Verify: `RequirementMappingTests` (`sysReq`, `softwareRequirement`, "System Requirement" match; `changeRequest`, `testcase` do not; manual mapping kept).
- [x] 2.3 Background type and role pass (design D2): stale after 24 h, 4 parallel, saves every 20 projects; full pass in `connection add/test/set-token`. Verify: `TypeDetectionTests` (300 projects: the base detection finishes first and the types follow; roles 404 → no roles; only GET).
- [x] 2.4 `polarion-mcp project types <CONN/PROJECT> [--set …|--auto]`. Verify: `ProjectTypesCommandTests` (show, set, unknown type text, auto).

## 3. Detection and probe

- [x] 3.1 Features "document list" and "fields metadata", with candidate paths per design D5/D6; 404 → "no". Verify: `CapabilityDetectionTests` (scenario "Instance before Polarion 2512", document list yes/no).
- [x] 3.2 Probe steps: incoming links query, `type` and `linkedWorkItems` options, fields metadata (global and project), spaces, documents, document parts. Verify: `ProbeCommandTests` (new lines present, output anonymised, only GET).

## 4. Shared tool parts

- [x] 4.1 `ResponseBuilder`: summary, total, more, no empty fields, budget, `nextCursor`, `remainingIds`, truncation note. Verify: `ResponseBuilderTests` (both budget scenarios).
- [x] 4.2 Cursor: encode, decode, hash check. Verify: `CursorTests` (round trip, mismatch text, garbage cursor).
- [x] 4.3 HTML to text (design D9). Verify: `HtmlTextTests` (paragraphs, lists, tables, entities, image, work item link).
- [x] 4.4 Schemas: `type` and `roles` enums from the union, no enum above 100 values; `document` and `changedSince` only with their feature; per-project value check. Verify: `ToolSchemaTests` (scenario "Two projects", >100 values, feature missing → parameter missing).
- [x] 4.5 `Describe(args)` for approval titles (design D10). Verify: `ToolPipelineTests` ("Claude Code wants to read 200 requirements in XPR_FW").

## 5. Tools

- [x] 5.1 `polarion_list_documents`. Verify: `ListDocumentsTests`.
- [x] 5.2 `polarion_list_fields` with metadata and sample sources, types and roles. Verify: `ListFieldsTests` (both sources, required "?", source text).
- [x] 5.3 `polarion_list_requirement_ids` with filters, `changedSince`, document filter and cursor. Verify: `ListRequirementIdsTests` (2500 IDs paged, changed since, cursor mismatch, document filter, no mapping → setup text).
- [x] 5.4 `polarion_get_requirements` with field selection and validation, defaults, `all`, HTML as text, notes, the 200 limit, and the one-by-one fallback. Verify: `GetRequirementsTests` (one test per scenario of "Reading requirements" and "Requirements only").
- [x] 5.5 `polarion_get_links`: outgoing and incoming, roles, direction, target details, left-out targets, incoming not supported. Verify: `GetLinksTests` (one test per scenario of "Links").
- [x] 5.6 Read-only guard over all read tools. Verify: `ReadOnlyGuardTests` (every request of every tool is GET).

## 6. Server

- [x] 6.1 Server instructions with requirement types and the staged-reading hint. Verify: `ServerInstructionsTests` (scenario "Requirement types named").
- [x] 6.2 `tools/list` lists the five read tools; `polarion_get_history` stays missing. Verify: `ServerProtocolTests` (tools/list plus a `tools/call` of `polarion_get_requirements` over in-memory streams against the fake).

## 7. Documentation and finish

- [x] 7.1 `docs/developer.md`: tools, `project types`, `settings.json`; CLAUDE.md unchanged unless commands change. Verify: review in the pull request.
- [x] 7.2 `openspec validate --all --strict`, pull request green, merge, archive. Verify: command output; change under `openspec/changes/archive/`.
