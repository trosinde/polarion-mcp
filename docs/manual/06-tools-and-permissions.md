# 5. Tools and permissions

## Tools

| Tool | Group | What it returns |
|---|---|---|
| `polarion_list_projects` | System | connections, the projects the AI may use, read and write rights, token status |
| `polarion_ping` | System | per connection: answers or not, interface, version, page size and detected features |
| `polarion_list_documents` | Read structure | documents (LiveDocs) of a project with space, ID and title |
| `polarion_list_fields` | Read structure | fields of a requirement type: ID, name, data type, standard or custom, allowed values, required; plus the project's requirement types and link roles |
| `polarion_list_requirement_ids` | Read requirements | only requirement IDs and the total, page by page; filters `type`, `status`, `query`, `changedSince`, `document` |
| `polarion_get_requirements` | Read requirements | up to 200 requirements per call with the chosen fields (default title, type, status, updated; `all` for every field); rich text as plain text |
| `polarion_get_links` | Read requirements | linked work items per requirement with role, direction (out, in), ID, type and title |

A tool or parameter is offered only where the detection found the feature, for example
`polarion_list_documents` only where the instance lists documents. `polarion_list_fields` uses the
fields metadata of Polarion 2512 and later, and otherwise derives the fields from a sample of
requirements; the answer names the source.

Change history is not offered: the Polarion REST API has no history endpoint yet.

### Reading in stages

The tools are made for reading large projects without flooding the AI's context:

1. `polarion_list_requirement_ids` for the IDs, following `nextCursor` while `more` is true;
2. `polarion_get_requirements` with only the needed fields, in packages of up to 200 IDs; IDs that did
   not fit come back in `remainingIds`;
3. `polarion_get_links` for the links.

Every answer stays within the response budget, 60 000 characters by default. You can change it in
`settings.json` in the data folder:

```json
{ "schema": 1, "responseBudgetChars": 60000 }
```

Allowed are 10 000 to 500 000 characters. A change applies from the next tool call.

## Permissions

Each call is checked against a mode:

| Mode | Effect |
|---|---|
| Allowed | the call runs |
| Ask | you approve or deny the call ([chapter 6](06-approvals.md)) |
| Blocked | the call is refused with "Tool blocked" |

Defaults: the read groups are Allowed, the write group will be Ask. The System group
(`polarion_list_projects`, `polarion_ping`) is always Allowed.

A mode can be set for a group or a single tool, at three levels: global, per connection and per
project. The deepest level wins: project and tool, project and group, connection and tool,
connection and group, tool, group, default. A mode can restrict what the token may do, never extend
it: a project the token cannot read stays refused.

The modes are stored in `permissions.json` in the data folder. Example: ask before reading
requirements of `PROJ-X`, and block the links tool everywhere:

```json
{
  "schema": 1,
  "global": { "groups": {}, "tools": { "polarion_get_links": "Blocked" } },
  "connections": {},
  "projects": {
    "POLARION/PROJ-X": { "groups": { "ReadRequirements": "Ask" }, "tools": {} }
  }
}
```

Group names: `ReadStructure`, `ReadRequirements`, `ReadHistory`, `WriteRequirements`. Running
servers read the file again at the next call.

Editing permissions with a user interface follows with the tray Manager (Change 4).
