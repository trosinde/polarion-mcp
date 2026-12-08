# 3. Connections and tokens

A connection is a Polarion server plus your token for it, under a short name such as `POLARION`. The
AI uses the short name only when a project ID exists on several servers.

In the examples, `polarion-mcp` stands for the full path of `polarion-mcp.exe`.

## Add a connection

```powershell
polarion-mcp connection add POLARION --url https://polarion.example.local/polarion --expires 2027-02-01
```

- The short name has 2–16 characters (letters, digits, `-` and `_`) and starts with a letter; it is
  stored in upper case.
- The URL must use HTTPS and contain no query or user name. Enter the base URL of Polarion, ending
  in `/polarion`.
- `--expires` is the expiry date of the token. It drives the token status (green, yellow, red);
  without it the status is "expiry unknown".
- The token is asked for without echo. You can also pipe it in, for example from a password
  manager's command line. **Never pass the token as an argument**: the command refuses `--token`.

Before it saves anything, the command tests the token: it detects the interface, the Polarion
version, the page size, the features and the readable projects, and proposes the requirement types
(see [chapter 4](04-projects-and-requirement-types.md)). If the test fails, nothing is saved.

## Check a connection

```powershell
polarion-mcp connection list
polarion-mcp connection test POLARION
```

`test` repeats the detection and prints a report:

```text
Server            reachable · 0.4 s
Interface         REST API v1
Polarion version  2512
Page size (max.)  1000 per call
Token             expires in 55 days
  read requirements in bulk      yes
  filter «changed since»         yes
  links & link types             yes
  field list & allowed values    yes
  document list                  yes
  fields metadata                yes
  change history                 not in REST API · postponed
Projects readable 12
Requirement types set for 12 of 12 projects
```

The server also repeats the detection in the background each time an MCP client starts it.

## Replace an expired token

```powershell
polarion-mcp connection set-token POLARION --expires 2027-08-01
```

The new token is tested first; if Polarion refuses it, the old one stays.

## Remove a connection

```powershell
polarion-mcp connection remove POLARION
```

This removes the connection, its encrypted token and its project settings.

## Several servers

Add one connection per server. Project IDs that exist on only one server are used as they are
(`PROJ-X`); a project ID that exists on several servers is written as `POLARION/PROJ-X`.

## With the tray Manager

Follows with the tray Manager (Change 4).
