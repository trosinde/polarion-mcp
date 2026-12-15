# 6. Tools and permissions

The AI does not reach Polarion directly. It can only call the **tools** that Polarion MCP offers,
and every call passes your **permissions** first. This chapter shows what the tools do, how the AI
uses them on a large project, and how you limit what it may call.

## What the AI can call

There are nine tools in four groups. The groups matter for permissions: you can allow, ask for or
block a whole group at once.

| Tool | Group | What it returns |
|---|---|---|
| `polarion_list_projects` | System | connections, the projects the AI may use, read and write rights, token status |
| `polarion_ping` | System | per connection: answers or not, interface, version, page size and detected features |
| `polarion_list_documents` | Read structure | documents (LiveDocs) of a project with space, ID and title |
| `polarion_list_fields` | Read structure | fields of a requirement type: ID, name, data type, standard or custom, allowed values, required; plus the project's requirement types and link roles |
| `polarion_list_requirement_ids` | Read requirements | only requirement IDs and the total, page by page; filters `type`, `status`, `query`, `changedSince`, `document` (IDs in document order; with `outline` also the chapter headings) |
| `polarion_get_requirements` | Read requirements | up to 200 requirements per call with the chosen fields (default title, type, status, updated; `all` for every field); rich text as plain text |
| `polarion_get_links` | Read requirements | linked work items per requirement with role, direction (out, in), ID, type and title |
| `polarion_update_fields` | Write requirements | changes field values of requirements; preview with old and new values, then per requirement updated, skipped or failed |
| `polarion_set_links` | Write requirements | adds or removes outgoing links of requirements; preview, then per link changed, skipped or failed |
| `polarion_create_requirements` | Write requirements | creates requirements (type and fields, at least title); preview, then the new IDs |
| `polarion_delete_requirements` | Write requirements | deletes requirements for good; preview, then per requirement deleted, skipped or failed |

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

**Reading a document in order.** With `document`, the IDs come in the order of the document, not
sorted by ID. With `outline` set to true, the answer also holds the chapter headings (`heading` text
and `level`) in front of the IDs they head. A filter never leaves an empty chapter, `total` counts only
requirements, and each page starts with the chapters that are open at its first ID, so the AI can read
every page on its own.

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

## Changing requirements

`polarion_update_fields` changes field values of existing requirements, `polarion_set_links` adds and
removes their links. Three things must agree first:

1. **Write switch** of the project is on ([chapter 5](05-projects-and-requirement-types.md#projects)).
   It is off for every new project. With the switch off, the tool is blocked there; when no project
   has it on, the AI does not see the tool at all.
2. **Permission** of the group Write requirements: Ask by default, so you approve every change
   ([chapter 7](07-approvals.md)).
3. **Token**: Polarion itself decides whether your user may change the item. Without the right the
   answer is "Token has no write access in PROJ-X". The detection never writes to test this, so
   write and links start as "?" and are learned from your real changes: an accepted change sets
   "yes", the answer 403 sets "no" and the AI no longer gets the write tools (or the link tool) for
   that project. Other errors change nothing. A new token sets everything back to "?". The Manager
   shows the result under "What this token can do" ([chapter 4](04-connections-and-tokens.md#with-the-tray-manager)).

How a change runs:

- The AI reads the requirements first and passes, per requirement, the `updated` value it read and
  the new field values. A requirement someone changed in between is **skipped** – nothing is
  overwritten.
- More than one requirement: the server first answers with a **preview** (old → new per field) and
  writes nothing. To apply, the AI sends the same changes again with the preview's ID. Different
  changes need a new preview.
- Values are checked before anything is sent: only fields of the requirement type, only text, rich
  text, enum, yes/no, number and date fields, only allowed enum value IDs, required fields not
  emptied. ID, type, author, created and updated are never written. Rich text is given as plain text.
- At most 100 requirements per call (`writeLimit` in `settings.json`, 1–1000).
- The answer lists per requirement: updated, skipped (with the reason) or failed (with Polarion's
  error), and a **job ID** such as `w-20261211-a1b2c3`.

### Links

`polarion_set_links` takes per link the requirement it starts from, the link role, the target
(`PROJ-X-40`, or `LAB/LAB-1` in another project of the same connection) and `add` or `remove`.

- Only outgoing links of requirements; the target may be any work item, such as a test case.
- Only link roles the project reports (`polarion_list_fields` lists them). The target must exist and
  its project must be available to the AI.
- An existing link is not added twice and a missing one is not removed: both are skipped.
- More than one link: preview first, as for fields. At most `writeLimit` links per call.

### Creating and deleting

`polarion_create_requirements` takes per requirement its type and its fields (at least `title`; all
fields Polarion marks as required must be given). The new requirements are standalone work items: they
are not placed in a document. `polarion_delete_requirements` takes per requirement its ID and the
`updated` value the AI read; a requirement changed since is skipped.

- Both follow the same rules as field changes: write switch, approval, preview for more than one
  requirement, at most `writeLimit` per call.
- Undo of a create job deletes the new requirements again. **Deleting cannot be undone**: the approval
  window says so.

### Undo

Polarion MCP keeps the old values of every job for 30 days, encrypted for your Windows user, in
`%LOCALAPPDATA%\PolarionMcpData\changes\`. To set them back:

- Manager: "Log", select the call, "Undo change". The confirmation lists what changes back.
- Command line: `polarion-mcp undo w-20261211-a1b2c3` (asks y/N; `--yes` skips the question).

Undo of a link job removes the added links and adds the removed ones again. A requirement that
changed again after the job is left alone and named. A job is undone at most once.

## Permissions

Each call is checked against a mode before it runs:

| Mode | Effect |
|---|---|
| Allowed | the call runs |
| Ask | you approve or deny the call ([chapter 7](07-approvals.md)) |
| Blocked | the call is refused with "Tool blocked" |

Defaults: the read groups are Allowed, the write group is Ask. The System group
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
then click Allowed, Ask or Blocked per group or tool. Rows without their own value show the inherited
mode, faded; ↺ brings a row back to the inherited mode. "Effective" is what the next call gets.
Running servers apply every change from their next call.

![Tools & permissions at the level POLARION / PROJ-X: polarion_get_links is set to Ask, the other tools inherit](images/manager-permissions.png)
