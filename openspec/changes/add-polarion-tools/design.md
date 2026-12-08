# Design: add-polarion-tools

## Context

See proposal.md – Why. Change 1 left these pieces in place:
- `ToolCatalog` already defines all phase 1 tools with group and feature, but without handlers.
- `ToolExecutor` runs the guardrail pipeline and resolves `project`.
- `PolarionClient` reads with paging, limits and error mapping.
- `CapabilityDetector` stores the features per connection.
- The project settings live in `connections.json`.
- Tests run against the in-process `FakePolarion`.

There is no Polarion instance to develop against. The paths below follow the Siemens REST docs and
the OpenAPI spec. Where they are not certain, the detection tries the known candidates and the probe
confirms them at the company (Change 1, task 8.3).

## Goals / Non-Goals

**Goals**
- The five read tools, stateless (every call goes to Polarion), with small answers inside a fixed
  budget.
- Requirement types per project that work without configuration and can be corrected where the
  guess is wrong.
- Everything testable on Linux against the fake; read code stays GET-only.

**Non-Goals**
- `polarion_get_history` (path C), contract fixtures and the Polarion simulator (Change 3), Manager
  controls for mapping and budget (Change 4), write tools (phase 2).
- Caching of field lists or types between calls beyond what the detection stores in
  `connections.json`.

## Decisions

### D1 – Requirement types and link roles per project

`ProjectSettings` gets these fields, all optional:
- `workItemTypes`: a list of `{id, name}`.
- `linkRoles`: a list of `{id, name}`.
- `requirementTypes`: a list of type IDs.
- `requirementTypesSource`: `auto` or `manual`.
- `typesDetectedAt`: a timestamp.

Old files stay valid; the schema stays 1.

- **Types:** `GET /projects/{p}/workitems/fields/type/actions/getAvailableOptions`. This is the same
  endpoint family the detection already uses for `status`.
- **Link roles:** `GET /projects/{p}/workitems/fields/linkedWorkItems/actions/getAvailableOptions`.
  This path is not certain; a new probe step checks it. If it fails, `linkRoles` stays empty and the
  roles have no enum.
- **Automatic mapping:** split the type ID and the type name into words at camelCase, `_`, `-` and
  spaces. A type counts as a requirement type if one word is `req` or starts with `requirement`. So
  `sysReq`, `softwareRequirement` and "System Requirement" match, while `changeRequest` does not.
  Without a match the mapping stays empty, and the tools say how to set it.
- **Manual mapping:** `polarion-mcp project types <CONN/PROJECT> [--set a,b | --auto]` shows the
  types, roles and the mapping, sets the mapping (`manual`), or returns to `auto`. The detection
  recomputes only an `auto` mapping, never a `manual` one.

Alternative considered: one global list (default `requirement`). Rejected because names differ per
project and the concept wants setup without configuration.

### D2 – When the per-project detection runs

The base detection of Change 1 is limited to 15 s at start. Two calls per project for 500 projects do
not fit in that time. The type and role detection therefore runs as a separate background pass after
the base detection:
- It covers offered projects without types or with types older than 24 h.
- It makes at most 4 parallel calls and saves every 20 projects.
- Each save lets `ToolListMonitor` send `tools/list_changed` when the enums change.
- `connection add`, `connection test` and `set-token` run it fully in the foreground.

### D3 – Schemas from the detection

| Parameter | Schema |
|---|---|
| `type` | `enum`: the union of the requirement types of all offered projects |
| `roles` | `enum`: the union of their link roles |

Above 100 values the `enum` is left out. The description then points to `polarion_list_fields`
(schema size). The handler always checks the value against the resolved project. An unknown value
fails with that project's list, for example "Unknown type “x” in XPR_FW. Requirement types: sysReq,
softwareRequirement".

`changedSince` exists only if a connection offers "changed since". `document` exists only if a
connection offers "document list". This follows the rule "missing feature → missing parameter".

### D4 – Requirements only

Every work item query of the tools adds `type:(<requirement types>)`.
- An explicit `type` must be one of them.
- `polarion_get_requirements` reports IDs that are not requirements, or do not exist, in `notes`.
- Without a mapping for the project, every requirement tool fails with "No requirement types set for
  XPR_FW. Work item types: … Set them with: polarion-mcp project types POLARION/XPR_FW --set <types>".

### D5 – Queries and paging

| Filter | Query term |
|---|---|
| type | `type:(a b)` |
| status | `status:(x y)` |
| AI query | `(<query>)` |
| `changedSince` | `updated:[YYYYMMDD TO 30000101]` |

The terms are combined with `AND`. `changedSince` uses the closed range that the detection proved;
the open form `TO *` waits for the probe result.

The ID list uses `GET /projects/{p}/workitems?query=…&fields[workitems]=id&page[size]=n&page[number]=k`.
Here `n` is the smaller of the detected limit and 1000.

The **cursor** is base64url JSON `{v:1, h, p}`. `h` is a hash of the project and filters; `p` is the
next page number. A cursor with another hash fails with "Cursor does not match this query – start
again without cursor". The server stores no cursors. A changed result set between pages is accepted
and documented.

**Document filter:** take the work item IDs from
`GET /projects/{p}/spaces/{s}/documents/{d}/parts` (at most 10 000). Filter them in chunks of 100 with
`id:(…) AND <filters>`, sort them, and page over the result. Each page recomputes this; documents
are small (2000 requirements: about 20 + 20 calls).

### D6 – Reading requirements and fields

- **Bulk read:** `query=id:(A B …) AND type:(…)` with `fields[workitems]=<chosen fields>`, in pages of
  the detected limit. Without "bulk read", the server reads `GET …/workitems/{id}` one by one, with at
  most 4 in parallel.
- **Field list:**

  | Source | Used when | What it gives |
  |---|---|---|
  | Fields metadata | The feature is detected | `getFieldsMetadata` (Polarion ≥ 2512; global and project-scoped paths are tried, the probe confirms) |
  | Sample | Otherwise | `@all` from up to 20 requirements of the type: field IDs, data types derived from the values, standard or custom from a fixed list of Polarion standard fields, required "?" |

  The answer says which source it used. Allowed values come from `getAvailableOptions` for fields of
  type enum: from the metadata, or in the sample source for the standard enum fields and for custom
  fields whose values look like enum IDs.
- **Field validation** in `polarion_get_requirements` uses the same field list, cheaply: for the
  sample source without the options calls. It costs one extra call per tool call, which is accepted
  because the server is stateless.
- **Defaults:** `title`, `type`, `status`, `updated`. `all` maps to `@all`. Empty fields are left out.
  `id` is always included.

### D7 – Links

**Outgoing links:** The `linkedWorkItems` relationship of each requirement is read in the bulk read.
Its linked-work-item resource IDs have the form `PROJ/WI/role/TPROJ/TWI`, which yields role and
target. Fallback: `GET …/workitems/{id}/linkedworkitems`.

**Incoming links:** the query `linkedWorkItems:<ID>` in the same project. The probe confirms the
syntax. If it fails, only outgoing links are returned, with a note "incoming links not supported by
this instance".

**Targets:**
- **Readable targets:** type and title are read in bulk per target project.
- **Targets the AI cannot see:** these are targets in hidden, unreadable or unknown projects, and
  targets that answer 403. They are left out and counted in `notes`, for example "PROJ_B: no read
  access – 3 links left out".
- **Non-requirement targets** (test cases, defects): ID, type and title only.
- **Filters:** `roles` and `direction` (`out`, `in`, `both`; default `both`).

### D8 – Response builder and budget

All tools answer through one `ResponseBuilder`. It writes compact JSON with `summary`, `total`, `more`
and the items, and checks the size before each item. If the next item would exceed the budget:
- List tools stop and return `more: true` with `nextCursor`.
- Package tools return `remainingIds`, and the AI calls again with them.

A single item larger than the budget gets its longest text field cut with "… [truncated]" and a
note.

The budget comes from `settings.json`:
- `{ "schema": 1, "responseBudgetChars": 60000 }`, allowed 10 000–500 000.
- Out of range or unreadable → the default, with a warning on stderr.
- The file is read with an mtime cache like `permissions.json`.

### D9 – HTML to text

The converter is written in-house (no package):
- Block tags and `<br>` become line breaks, and `<li>` becomes "- ".
- Table cells become " | ".
- `<img>` becomes "[image]".
- Polarion work item links (`data-item-id`) become "[XPR-2]".
- All other tags are dropped, entities are decoded with `WebUtility.HtmlDecode`, and blank lines are
  collapsed.

It applies to every field of type `text/html`.

### D10 – Approval summary

`ToolDefinition` gets an optional `Describe(args)` that returns the object of the sentence. Examples:
- `polarion_get_requirements` with 200 IDs → "read 200 requirements".
- `polarion_list_requirement_ids` → "list requirement IDs".

The title becomes "<client> wants to <describe> in <project>", as the approval-flow spec already
requires. Change 1 used the generic "read data".

## Risks / Trade-offs

- **Endpoint paths are uncertain** (documents, fields metadata, link roles, incoming links) → each has
  a candidate list or a fallback. The feature is "no" when nothing answers, and the probe steps settle
  it at the company. Wrong paths hide a tool or parameter; they never break other tools.
- **The sample field list misses fields that no sampled requirement has set** → the answer says
  "source: sample of N requirements" and lists `required: "?"`. Polarion ≥ 2512 uses the metadata.
- **Field validation adds one call per `polarion_get_requirements`** → accepted (stateless); about
  0.3 s.
- **The automatic mapping can be wrong** → it is shown in `polarion_list_fields`, the instructions and
  `project types`, and a manual mapping is never overwritten.
- **Large unions make big schemas** → no enum above 100 values (D3).
- **The cursor is not a snapshot** → items may move between pages when requirements change; the tool
  description says so.

## Migration Plan

New optional fields in `connections.json`, filled by the next detection. `settings.json` is created
only when a value is written; missing means defaults. Rollback to Change 1 ignores the unknown fields.
