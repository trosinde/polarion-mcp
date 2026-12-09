# 6. Tools and permissions

The AI does not reach Polarion directly. It can only call the **tools** that Polarion MCP offers,
and every call passes your **permissions** first. This chapter shows what the tools do, how the AI
uses them on a large project, and how you limit what it may call.

## What the AI can call

There are seven tools in three groups. The groups matter for permissions: you can allow, ask for or
block a whole group at once.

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

## Reading a project in stages

A project with thousands of requirements does not fit into what an AI can take in at once. The tools
are therefore made for reading in stages, and the server tells the AI so when it starts. Here is the
whole sequence for one question.

**Step 1 – only the IDs.** `polarion_list_requirement_ids` returns IDs and the total, filtered by
type, status, a Polarion query, a date or a document. For large results it pages: while `more` is
true, the AI calls again with `nextCursor`.

![The AI calls polarion_list_requirement_ids with project PROJ-X, type sysReq and status draft and gets 4 IDs](images/chat-requirement-ids.svg)

*Illustration: real tool call and result against a test server; the AI's wording varies.*

**Step 2 – only the needed fields.** `polarion_get_requirements` reads up to 200 IDs per call, with
only the fields the AI asks for. IDs that did not fit into the answer come back in `remainingIds`
for the next call.

![The AI calls polarion_get_requirements for three IDs with the fields title and status](images/chat-get-requirements.svg)

*Illustration: real tool call and result against a test server; the AI's wording varies.*

**Step 3 – the links.** `polarion_get_links` returns the linked work items with role and
direction, for example the test case that verifies a requirement.

![The AI calls polarion_get_links for PX-5 and gets a relates_to link and a test case that verifies it](images/chat-get-links.svg)

*Illustration: real tool call and result against a test server; the AI's wording varies.*

Every answer stays within the response budget, 60 000 characters by default. You can change it in
`settings.json` in the data folder:

```json
{ "schema": 1, "responseBudgetChars": 60000 }
```

Allowed are 10 000 to 500 000 characters. A change applies from the next tool call.

## Permissions

Each call is checked against a mode before it runs:

| Mode | Effect |
|---|---|
| Allowed | the call runs |
| Ask | you approve or deny the call ([chapter 7](07-approvals.md)) |
| Blocked | the call is refused with "Tool blocked" |

Defaults: the read groups are Allowed, the write group will be Ask. The System group
(`polarion_list_projects`, `polarion_ping`) is always Allowed, so the AI can always tell you what it
may use and whether the connection works.

A mode can be set for a group or a single tool, at three levels: global, per connection and per
project. The deepest level wins: project and tool, project and group, connection and tool,
connection and group, tool, group, default. A mode can restrict what the token may do, never extend
it: a project the token cannot read stays refused.

The modes are stored in `permissions.json` in the data folder
(`%LOCALAPPDATA%\PolarionMcpData\permissions.json`). Without the file, the defaults apply. Running
servers read the file again at the next call. Group names: `ReadStructure`, `ReadRequirements`,
`ReadHistory`, `WriteRequirements`.

### Example 1: ask before reading one project

Requirements of `PROJ-X` are sensitive; everything else may be read freely.

```json
{
  "schema": 1,
  "global": { "groups": {}, "tools": {} },
  "connections": {},
  "projects": {
    "POLARION/PROJ-X": { "groups": { "ReadRequirements": "Ask" }, "tools": {} }
  }
}
```

**Meaning:** the AI may read requirements and links of every project, but for `PROJ-X` each such call
waits for your approval.

### Example 2: block one tool everywhere

The AI should not follow links at all.

```json
{
  "schema": 1,
  "global": { "groups": {}, "tools": { "polarion_get_links": "Blocked" } },
  "connections": {},
  "projects": {}
}
```

**Meaning:** the AI may read requirements of every project, but not their links:
`polarion_get_links` disappears from the AI's tool list, and a call is refused with "Tool blocked".

### Example 3: only one project

The AI should work with `PROJ-X` and nothing else on this server.

```json
{
  "schema": 1,
  "global": { "groups": {}, "tools": {} },
  "connections": {
    "POLARION": { "groups": { "ReadStructure": "Blocked", "ReadRequirements": "Blocked" }, "tools": {} }
  },
  "projects": {
    "POLARION/PROJ-X": { "groups": { "ReadStructure": "Allowed", "ReadRequirements": "Allowed" }, "tools": {} }
  }
}
```

**Meaning:** the AI may read structure and requirements of `PROJ-X` only. The tool descriptions name
the projects where a tool is not available, and a call for another project of `POLARION` is refused:

![The AI calls polarion_list_requirement_ids for PROJ-Y and gets the error Tool blocked](images/chat-blocked.svg)

*Illustration: real tool call and result against a test server; the AI's wording varies.*

## In the Manager

"Tools & permissions" edits `permissions.json`. Choose the level (global, a connection or a project),
then a mode per group or tool. Rows without their own value show the inherited mode, faded;
"Remove override" brings a row back to the inherited mode. "Effective" is what the next call gets.
Running servers apply every change from their next call.

![Tools & permissions at the level POLARION / PROJ-X: polarion_get_links is set to Ask, the other tools inherit](images/manager-permissions.png)
