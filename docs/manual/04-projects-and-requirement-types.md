# 4. Projects and requirement types

## Projects

Every project your token can read appears automatically after `connection add` or
`connection test`, with these defaults:

| Setting | Default | Meaning |
|---|---|---|
| visible | yes | the AI may use the project |
| read | from the detection | "yes" when the token can read the project |
| write | off | writing is not available in this phase |

A project the token can no longer read keeps its settings and gets read "no"; the tools refuse it.
`polarion_list_projects` shows the AI exactly the projects it may use.

Hiding single projects follows with the tray Manager (Change 4). Until then you can block the
tools for a project in `permissions.json` ([chapter 5](05-tools-and-permissions.md)).

## Requirement types

Polarion stores requirements, test cases, change requests and more as work items. The tools return
only requirements: work items whose type is a requirement type of the project. Other work items
appear only as link targets.

The detection proposes the requirement types per project. A type counts as a requirement type when
its ID or name, split into words at camelCase, `_`, `-` and spaces, contains the word `req` or a word
starting with `requirement`. Examples: `sysReq`, `softwareRequirement`, "System Requirement" are
requirement types; `changeRequest` and `testCase` are not.

### Show the mapping

```powershell
polarion-mcp project types POLARION/PROJ-X
```

```text
Project           POLARION/PROJ-X (Project X)
Work item types   sysReq (System Requirement), testCase (Test Case), changeRequest (Change Request)
Link roles        parent (has parent), verifies (verifies)
Requirement types sysReq (automatic)
Detected          2026-12-08 09:14
```

### Correct the mapping

```powershell
polarion-mcp project types POLARION/PROJ-X --set sysReq,specItem   # manual
polarion-mcp project types POLARION/PROJ-X --auto                  # back to automatic
```

- `--set` takes the type IDs from the "Work item types" line. Unknown types are refused.
- A manual mapping is never overwritten by the detection.
- A project without requirement types returns no requirements; the server instructions tell the AI
  how to fix it.

Running servers notice the change and tell the MCP client that the tool list changed, so the AI sees
the new types without a restart.

### Refresh

The types and link roles are read again by `connection add`, `connection test` and
`connection set-token`, and in the background at server start for projects whose types are missing
or older than 24 hours.
