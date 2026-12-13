# 10. Troubleshooting

Find what you see in the sections below: first the messages the AI passes on from a tool, then the
messages of the command line, then situations without a message. The table at the end lists every
message in one place.

## Start here

Two checks show most problems at once. On the command line:

```powershell
polarion-mcp connection test POLARION
```

It shows whether the server answers, which interface and features it found, the token status and
the readable projects ([chapter 4](04-connections-and-tokens.md#what-the-test-checks) explains each
line). In the AI client, ask "Is the Polarion connection working?": the AI runs the same check with
`polarion_ping`.

## The AI says

The AI usually repeats the message of the tool in its own words. If you are unsure, open the tool
result in your client; the message there is exactly one of those below.

### 401 Token expired or invalid

Polarion refused your token: it expired, was revoked, or belongs to another server.

![The AI calls polarion_list_requirement_ids and gets 401 Token expired or invalid; it asks the user to replace the token](images/chat-token-expired.svg)

*Illustration: real tool call and result against a test server; the AI's wording varies.*

Create a new token in Polarion and replace it:

```powershell
polarion-mcp connection set-token POLARION --expires 2027-08-01
```

### Tool blocked

Your `permissions.json` blocks this tool for this project, connection or everywhere.

![The AI calls polarion_list_requirement_ids for PROJ-Y and gets the error Tool blocked](images/chat-blocked.svg)

*Illustration: real tool call and result against a test server; the AI's wording varies.*

If the block is not intended, change the mode in `permissions.json`
([chapter 6](06-tools-and-permissions.md)). The activity log shows the call with the outcome
"Blocked" ([chapter 9](09-activity-log.md)).

### 403 No access, No access to … or No read access to …

The project is hidden, or your token cannot read the project or the item (any more). Run
`polarion-mcp connection test POLARION` to refresh the rights. If the project should be readable,
ask your Polarion administrator for read rights.

### 404 Not found or Unknown project “…”

The project, requirement or document does not exist under this ID. Ask the AI to call
`polarion_list_projects`; it lists the IDs it may use.

### 429 Polarion is busy or 503 Polarion unavailable

Polarion limits the request rate, or is down or in maintenance. The server already retried once.
Wait a moment and ask again.

### Polarion did not answer within 30 s

A single call took longer than 30 seconds. Ask for less at once: fewer IDs per call, fewer fields,
or a narrower filter.

### Server unreachable

No network connection to Polarion: network, VPN, proxy or certificate. Open the Polarion URL in a
browser on the same computer. If that works but Polarion MCP cannot connect, a proxy or certificate
that only your browser knows is the likely cause; ask your IT.

### Not supported by POLARION: …

The server lacks the feature, for example the document list. Nothing to do: the tool or option is
not offered for that connection. `connection test` lists the features.

### Polarion MCP Manager not running – approval not possible

The permission for this call is Ask, and approvals need the tray Manager
([chapter 7](07-approvals.md)). Start `PolarionMcp.Manager.exe`, or set the mode to Allowed or
Blocked.

## The command line says

### 401 Token expired or invalid and Nothing saved

`connection add` tested the token and Polarion refused it. Nothing was saved; run the command again
with a valid token.

![The connection add command with a wrong token prints 401 Token expired or invalid and Nothing saved](images/cli-connection-add-wrong-token.svg)

With `connection set-token`, the message is followed by "Token not replaced." and the old token
stays.

### 401 in the Server line of connection test

The stored token expired. The report keeps the features found last time:

![The connection test command with an expired token prints 401 Token expired or invalid in the Server line and Token expired](images/cli-connection-test-expired.svg)

Replace the token with `polarion-mcp connection set-token POLARION`.

### Polarion REST API not available on this server

The address is wrong, or the REST API is switched off. Polarion MCP adds `/polarion` to a server
root and cuts pasted page addresses, so `https://polarion.example.local` becomes
`https://polarion.example.local/polarion`. If your server uses another path, give the full path, for
example `https://polarion.example.local/custom/polarion`. If the address is right, ask your Polarion
administrator to enable the REST API.

### 403 The token may not list projects

The token can read projects but may not list all of them. Name the projects with `--project` or
paste a project URL; see
[chapter 4](04-connections-and-tokens.md#token-that-may-not-list-projects).

### Token not readable – please replace it

The encrypted token file is missing, damaged or belongs to another Windows user – for example after
copying the data folder to another computer. Store the token again with
`polarion-mcp connection set-token POLARION`.

### Unknown connection “…”

The short name does not exist. `polarion-mcp connection list` shows the connections.

## No requirements returned

The project has no requirement types, or the wrong ones. Check them with
`polarion-mcp project types POLARION/PROJ-X` and set them with `--set`
([chapter 5](05-projects-and-requirement-types.md)).

## A tool is missing

The detection did not find the feature at this instance. `connection test` lists each feature with
"yes", "no" or "?". A feature switched on later in Polarion is found at the next `connection test`
or server start.

## The AI client shows no Polarion tools

- Check that "MCP clients" in the Manager shows the client as "set up", and restart the client
  ([chapter 8](08-mcp-clients.md)).
- Check the path to `polarion-mcp.exe` in the client configuration.
- Run `polarion-mcp.exe --version` in a terminal.
- The server writes its diagnostics to stderr; most clients show them in their MCP log.

## The Manager's MCP clients page says

### File faulty, Not added

> “Not added” – “The file was not changed.” and the reason

The client's configuration file is not valid JSON, so the Manager writes nothing into it; the side
shows "File faulty". Fix the file in an editor, or use "Copy prompt" and let the assistant do the
setup ([chapter 8](08-mcp-clients.md#setup-prompt)). Without a reason (only a Windows message), the
file is read-only or open in the client: quit the client and try again.

### OpenCode: entry on both levels

> “polarion” is under “mcp” and under “mcp” → “servers” – keep one

`opencode.json` has the entry `polarion` directly under `mcp` (OpenCode 1.x) and under `mcp` →
`servers` (OpenCode 2.x); the side shows "check". Keep the level of your OpenCode version
(`opencode --version`) and delete the other entry, or use "Copy prompt" and paste it into OpenCode.

### Copilot CLI not found

> Copilot CLI (“copilot”) not found on PATH – copy the command or write the file.

The command `copilot` is not on the search path. "Write to config" writes the entry without the
CLI; or "Copy command" and run it in a terminal where `copilot` works.

### Claude Code not found

> Claude Code CLI (“claude”) not found. Copy the command and run it in a terminal.

"Run" needs the command `claude` on the search path. Use "Copy command" and run it in a terminal
where `claude` works.

## Sending details for an unknown instance

When the detection gets something wrong, `probe` collects anonymised evidence:

```powershell
polarion-mcp probe POLARION --out probe-results
```

It sends only GET requests and replaces IDs, names, texts, URLs and dates. Check the files before you
share them.

## All messages

| Message | Cause | What to do |
|---|---|---|
| 401 Token expired or invalid | Polarion refused the token | create a new token in Polarion, then `connection set-token` |
| 403 No access | the token may not read this project or item | ask the Polarion administrator for read rights |
| 403 The token may not list projects – … | the token may read projects but not list them | name the projects: `--project` or `connection add-project` |
| 404 Not found | project, requirement or document does not exist | check the ID; `polarion_list_projects` lists the projects |
| 429 Polarion is busy – try again later | Polarion limits the request rate | the server retried once; wait and ask again |
| 503 Polarion unavailable – try again later | Polarion is down or in maintenance | the server retried once; try again later |
| Polarion did not answer within 30 s | a call took longer than 30 seconds | narrow the request, for example fewer IDs or fields |
| Server unreachable | no connection: network, VPN, proxy, certificate | open the Polarion URL in a browser on the same machine |
| Token not readable – please replace it | the token file is missing or belongs to another Windows user | `connection set-token` |
| Not supported by POLARION: … | the instance lacks the feature, for example the document list | nothing; the tool is not offered for that connection |
| Polarion REST API not available on this server | the REST API is switched off or the URL is wrong | check the URL (server root or `…/polarion`); ask the administrator to enable the REST API |
| Unknown project “…” | no connection has a project with this ID | `polarion_list_projects` lists the available IDs |
| No access to … / No read access to … | the project is hidden, or the token can no longer read it | `connection test` refreshes the rights |
| Tool blocked | `permissions.json` blocks the tool | [chapter 6](06-tools-and-permissions.md) |
| Polarion MCP Manager not running – approval not possible | the permission is Ask and the Manager is not running | [chapter 7](07-approvals.md) |

