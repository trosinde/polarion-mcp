# 5. Projects and requirement types

Polarion stores requirements, test cases, change requests and more as **work items**, each with a
type. The AI should get your requirements, not every work item, so Polarion MCP keeps for each
project a list of **requirement types**. The tools return only work items of these types; other work
items appear only as link targets, for example the test case that verifies a requirement.

Polarion MCP proposes the requirement types itself. You look at them once per project you use, and
correct them when your project names its types differently.

## Check a project

```powershell
polarion-mcp project types POLARION/PROJ-X
```

![The project types command lists the work item types, link roles and the requirement types sysReq and softwareRequirement of PROJ-X](images/cli-project-types.svg)

| Line | Meaning |
|---|---|
| Work item types | every type of the project, as ID and name; `--set` takes the IDs |
| Link roles | how work items can be linked, for example "verifies"; the AI sees them in `polarion_get_links` |
| Requirement types | the types the tools treat as requirements, and whether they were chosen automatically or by you |
| Detected | when the types were last read from Polarion |

In this example the detection chose `sysReq` and `softwareRequirement`, and left out `testCase` and
`changeRequest`. That is right for this project, so there is nothing to do.

## How the automatic choice works

A type counts as a requirement type when its ID or name, split into words at camelCase, `_`, `-`
and spaces, contains the word `req` or a word starting with `requirement`.

| Type | Requirement type? | Why |
|---|---|---|
| `sysReq` "System Requirement" | yes | the word `req` |
| `softwareRequirement` | yes | a word starting with `requirement` |
| `changeRequest` | no | `request` is not `req` |
| `testCase` | no | neither word |
| `stakeholderNeed` "Stakeholder Need" | no | neither word – set it by hand if it holds requirements |

## Correct the mapping

Say the AI should see only the system requirements of `PROJ-X`, not the software requirements. Set
the list by hand with the type IDs from the "Work item types" line; `--auto` returns to the
automatic choice:

```powershell
polarion-mcp project types POLARION/PROJ-X --set sysReq
polarion-mcp project types POLARION/PROJ-X --auto
```

![The project types command with --set sysReq shows Requirement types sysReq (manual); with --auto it shows sysReq, softwareRequirement (automatic) again](images/cli-project-types-set.svg)

- `--set` takes one or more type IDs, separated by commas: `--set sysReq,stakeholderNeed`.
  Unknown types are refused with the list of known ones.
- A manual mapping is never overwritten by the detection.
- Running AI clients notice the change and update their tool list without a restart.

## When requirements come back empty

If a project names its requirement types in a way the automatic choice does not recognise, the
project has no requirement types, and the AI gets no requirements from it. `connection test` tells
you which projects are affected:

```text
Requirement types set for 3 of 4 projects
  none in: PROJ-Y – set them with: polarion-mcp project types POLARION/<project> --set <types>
```

Look up the types of that project and set the right ones:

```powershell
polarion-mcp project types POLARION/PROJ-Y
polarion-mcp project types POLARION/PROJ-Y --set stakeholderNeed
```

The server also tells the AI how to recognise this case, so the AI may point you here itself.

## Projects

Every project your token can read appears automatically after `connection add` or
`connection test`. When the token may not list projects, only the projects you named appear
([chapter 4](04-connections-and-tokens.md#token-that-may-not-list-projects)). Each project gets these settings:

| Setting | Default | Meaning |
|---|---|---|
| visible | yes | the AI may use the project |
| read | from the detection | "yes" when the token can read the project |
| write | off | the AI may change field values in the project ([chapter 6](06-tools-and-permissions.md#changing-requirements)) |

Switch writing on or off with

```powershell
polarion-mcp project write POLARION/PROJ-X on
polarion-mcp project write POLARION/PROJ-X off
```

or with "Allow the AI to change requirements in this project" in the Manager's "Projects & fields".

A project the token can no longer read keeps its settings and gets read "no"; the tools refuse it.
`polarion_list_projects` shows the AI exactly the projects it may use.

In the Manager, "Projects & fields" lists the projects with a check box "visible". A hidden project
is refused at the next call and left out of what the AI is told; no restart needed. The same view
sets the requirement types ("Save requirement types" or "Choose automatically") and reads the fields
of a type from Polarion on request.

![Projects & fields: PROJ-X with its work item types, the requirement types and the fields read from Polarion](images/manager-projects.png)

## Refresh

The types and link roles are read again by `connection add`, `connection test` and
`connection set-token`, and in the background at server start for projects whose types are missing
or older than 24 hours.
