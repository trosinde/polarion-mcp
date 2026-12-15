# 4. Connections and tokens

A **connection** is a Polarion server plus your personal access token for it, under a short name
such as `POLARION`. You need one connection per Polarion server; most people have exactly one. The
AI never sees the token: it names projects, and Polarion MCP picks the connection and the token.

You set up connections once, on the command line. Afterwards you come back here when a token
expires, when you get access to a second server, or when the AI cannot read a project.

In the examples, `polarion-mcp` stands for the full path of `polarion-mcp.exe`
([chapter 3](03-installation.md) shows how to set the alias).

## Add a connection

```powershell
polarion-mcp connection add POLARION --url https://polarion.example.local/polarion --expires 2027-02-01
```

The command asks for the token without showing it, tests it, and saves the connection only if the
test passes:

![The connection add command asks for the token without echo, tests the server and prints a report ending in Saved POLARION](images/cli-connection-add.svg)

The screenshot was taken without `--expires`, so the token line says "expiry unknown". With the
option it shows how many days are left and warns you in time.

The rules for the parts of the command:

- **Short name**: 2–16 characters (letters, digits, `-` and `_`), starting with a letter. It is
  stored in upper case.
- **URL**: the address of Polarion, with HTTPS and without a user name. You can paste the address
  from the browser: the server root, `…/polarion` or a project page such as
  `https://polarion.example.local/polarion/#/project/PROJ-X/home` all become
  `https://polarion.example.local/polarion`. A project in the pasted address is added as if you had
  named it with `--project`.
- **`--project`**: a project ID or a project URL; repeat it for several projects. Only needed when
  the token may not list projects (see [Token that may not list projects](#token-that-may-not-list-projects)).
- **`--expires`**: the expiry date of the token as `yyyy-mm-dd`. It drives the token status
  (green, yellow, red); without it the status is "expiry unknown".
- **Token**: typed or pasted without echo. You can also pipe it in, for example from a password
  manager's command line. **Never pass the token as an argument**: the command refuses `--token`.

If the test fails, nothing is saved and the command says why:

![The connection add command with a wrong token prints 401 Token expired or invalid and Nothing saved](images/cli-connection-add-wrong-token.svg)

## What the test checks

`connection add`, `connection test` and `connection set-token` run the same detection. It answers
three questions: can Polarion MCP reach the server with this token, what can this server do, and
which projects can the token read. You see the answers in the report:

```powershell
polarion-mcp connection test POLARION
```

![The connection test command prints a report: server reachable, REST API v1, Polarion version 2512, the features and 4 readable projects](images/cli-connection-test.svg)

| Line | Meaning |
|---|---|
| Server | "reachable" with the answer time, or the error, for example "401 Token expired or invalid" |
| Interface | the Polarion REST API version that answered |
| Polarion version | the server version; some features depend on it |
| Page size (max.) | the most items Polarion returns per call; the tools page through larger results |
| Token | the token status from the expiry date: days left, "expired" or "expiry unknown" |
| features | "yes", "no" or "?" (not determined); a "no" removes the matching tool or option for this connection |
| Projects readable | the projects the token can read; each appears for the AI |
| Requirement types set | for how many projects Polarion MCP knows the requirement types ([chapter 5](05-projects-and-requirement-types.md)) |

The server also repeats the detection in the background each time an AI client starts it, so a
feature switched on later in Polarion appears without you doing anything.

When Polarion refuses the token, the report keeps the features found last time and marks the
token as expired:

![The connection test command with an expired token prints 401 Token expired or invalid in the Server line and Token expired](images/cli-connection-test-expired.svg)

## See all connections

```powershell
polarion-mcp connection list
```

![The connection list command prints one line for POLARION with its URL, token status, 4 projects and the interface](images/cli-connection-list.svg)

## Replace an expired token

Create a new token in Polarion, then:

```powershell
polarion-mcp connection set-token POLARION --expires 2027-08-01
```

The new token is tested first; if Polarion refuses it, the old one stays and the command says
"Token not replaced.". Running AI clients use the new token from their next call.

## Remove a connection

```powershell
polarion-mcp connection remove POLARION
```

This removes the connection, its encrypted token and its project settings. Your permissions file
and the activity log stay.

## Token that may not list projects

Some Polarion servers do not let a personal token list all projects, while it can still read the
projects it has rights for. The test then cannot find the projects itself, and `connection add`
stops with

```text
403 The token may not list projects – name the project: --project <ID>, or paste a project URL (…/polarion/#/project/<ID>)
```

Name the projects you need; all projects of one server share one connection and one token:

```powershell
polarion-mcp connection add POLARION --url https://polarion.example.local/polarion --project PROJ-X --project PROJ-Y
polarion-mcp connection add-project POLARION PROJ-Z
```

`add-project` also takes a project URL. It tests the connection again and keeps the project only
when the token can read it; otherwise it prints "Project “PROJ-Z” is not readable with this token".
The test report says "token may not list projects – only named ones". `polarion_ping` then checks
the server by reading the first named project.

To drop a project again, with all its settings:

```powershell
polarion-mcp connection remove-project POLARION PROJ-Z
```

The last project of such a connection stays: "A connection needs at least one project when the
token may not list projects".

## Several servers

Add one connection per server, each with its own short name and token:

```powershell
polarion-mcp connection add POLARION --url https://polarion.example.local/polarion
polarion-mcp connection add POLARION-TEST --url https://polarion-test.example.local/polarion
```

The AI writes a project ID as it is (`PROJ-X`) when only one server has it. A project ID that exists
on several servers is written with the short name in front: `POLARION/PROJ-X`.

## With the tray Manager

"Connections & tokens" does the same as the commands above, with the same test: "Test and save"
saves a connection only when the test passed, "Replace token" tests the new token first. The token
field stays empty for a saved connection – the token cannot be shown again.

**Projects.** The list on the left shows each connection with its projects below it; "R" and "W"
show whether the token can read and write there. Next to it, "Projects (N)" lists the projects of
the selected connection with read (R), write (W) and links (L). To add one, type its ID or paste its
Polarion address into "Project ID or Polarion address" and click "Add project"; for a new connection
the project goes along with "Test and save". The line below says "Project PROJ-Z added to POLARION."
or why the project was not added. The ✕ in a row removes the project after a question. When the
token may list projects, "Discover projects" adds every project it can see; when Polarion refuses
the list, the button is off and the page says "Polarion refused the project list (403), so projects
are added by hand."

**What this token can do.** Three tiles show read, write and links for the selected connection:
green "Works" in every project, yellow "Partly", red "Blocked". A green tile needs no details. Click
a yellow or red tile and the project table shows only the projects where it does not work, each with
the reason and what to do: "Not tested yet – the first change shows it.", "Polarion refused it (403).
Ask the Polarion admin." or "Write switch is off – switch it on under Projects & fields." "Show all"
brings back the full table. Write and links are learned from real changes only, see
[chapter 6](06-tools-and-permissions.md#changing-requirements).

![Connections & tokens: the connection POLARION with its projects, the project table with read, write and links, the tiles What this token can do and the connection test](images/manager-connections.png)

The tray menu lists every connection with a status dot and its token hint; a click opens it here. Once a
day the Manager shows a balloon for each token that expires within its reminder days or has expired.

The token expiry is green, yellow when the reminder period has started, and red when it has
expired.
