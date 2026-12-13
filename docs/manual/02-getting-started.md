# 2. Getting started

This chapter takes you once through the whole way: from the program on your disk to the first
answer about your requirements in an AI client. It takes about ten minutes. Each step says what to
do, why, and what you should see. If you see something else, the step tells you where to look.

You need:

- Windows 10 or 11 and your normal user account (no admin rights);
- the address of your Polarion server, for example `https://polarion.example.local/polarion`;
- a Polarion account that can read at least one project;
- an AI client that supports MCP. This chapter uses Claude Code; [chapter 8](08-mcp-clients.md)
  shows Claude Desktop, Copilot CLI, VS Code and OpenCode.

The screenshots come from a test server that simulates Polarion. Your project names, IDs and numbers
will differ.

## Step 1: Install and check it

Download `PolarionMcp-win-Setup.exe` from the latest release on GitHub and run it
([chapter 3](03-installation.md) has the details). It needs no admin rights and starts the Manager;
each step below can also be done there, in "Connections & tokens" and "Projects & fields". This chapter also shows the command line;
give the server a short name for this PowerShell session, so the commands below work as shown:

```powershell
Set-Alias polarion-mcp "$env:LOCALAPPDATA\PolarionMcp\current\polarion-mcp.exe"
polarion-mcp --version
```

![PowerShell running polarion-mcp --version, which prints the program name and version](images/cli-version.svg)

**If you see something else:** "The term 'polarion-mcp' is not recognized" means the alias is
missing in this window – run the `Set-Alias` line again. If the file is not found, the setup did not
finish; run it again ([chapter 3](03-installation.md)).

## Step 2: Create a personal access token in Polarion

Polarion MCP reads Polarion with your rights, through the Polarion REST API. It identifies itself
with a personal access token instead of your password.

1. Open Polarion in the browser and go to your user account page.
2. Create a new personal access token. Give it an expiry date and write the date down.
3. Copy the token. Polarion shows it only once.

Keep the token in the clipboard for the next step. You will not need it again afterwards:
Polarion MCP stores it encrypted for your Windows user. When the token expires, you replace it
with one command ([chapter 4](04-connections-and-tokens.md#replace-an-expired-token)).

**If you see something else:** if your account page offers no personal access tokens, the
REST API or tokens are switched off on your server. Ask your Polarion administrator.

## Step 3: Add the connection

A connection is your Polarion server plus your token under a short name. `POLARION` is a good name
if you have only one server.

```powershell
polarion-mcp connection add POLARION --url https://polarion.example.local/polarion
```

The command asks for the token. Paste it and press Enter; nothing appears while you paste, which is
intended. Before it saves anything, the command tests the token and looks at what your server can
do:

![The connection add command asks for the token without echo, tests the server and prints a report ending in Saved POLARION](images/cli-connection-add.svg)

What the report tells you:

- **Server reachable** and the **Polarion version**: the server answered with your token.
- **Page size**: how many items Polarion returns per call; the tools page through larger results
  for you.
- **Token expiry unknown**: you did not give an expiry date. Add `--expires 2027-02-01` (your date)
  next time, or later with `connection set-token`, and the status warns you before the token
  expires.
- **Features**: what the AI can use on this server. A "no" removes the matching tool or option.
  "change history" is not offered yet because the Polarion REST API has no history endpoint.
- **Projects readable** and **requirement types set**: how many projects your token can read, and
  for how many of them Polarion MCP knows which work items are requirements.

**If you see something else:** "401 Token expired or invalid" means Polarion refused the token.
Nothing was saved, so run the same command again with a fresh token:

![The connection add command with a wrong token prints 401 Token expired or invalid and Nothing saved](images/cli-connection-add-wrong-token.svg)

"Server unreachable" or "Polarion REST API not available on this server" point to the address or
the network – see [chapter 10](10-troubleshooting.md#the-command-line-says). All options of the
command are in [chapter 4](04-connections-and-tokens.md).

## Step 4: Check what counts as a requirement

Polarion stores requirements, test cases, change requests and more as work items. The AI should get
your requirements only, so Polarion MCP keeps per project a list of requirement types. It proposed
them during the test; check them for a project you know:

```powershell
polarion-mcp project types POLARION/PROJ-X
```

![The project types command lists the work item types, link roles and the requirement types sysReq and softwareRequirement of PROJ-X](images/cli-project-types.svg)

The line **Requirement types** should list the types your team uses for requirements. Here the
detection chose `sysReq` and `softwareRequirement` and left out test cases and change requests.

**If you see something else:** if the line says "none" or lists the wrong types, set them by hand
with `--set` – [chapter 5](05-projects-and-requirement-types.md) shows how. A project without
requirement types returns no requirements to the AI.

## Step 5: Register the server in your AI client

The AI client starts Polarion MCP itself whenever it needs it. You only tell it where the program
is. In Claude Code:

```powershell
claude mcp add --scope user polarion -- "$env:LOCALAPPDATA\PolarionMcp\current\polarion-mcp.exe" --stdio
claude mcp list
```

`claude mcp list` shows `polarion` as connected. The client configuration contains only the path
to the program, never your token.

**If you see something else:** if `polarion` is listed as failed, run the path from the command
above with `--version` in PowerShell. If that works, see
[chapter 10](10-troubleshooting.md#the-ai-client-shows-no-polarion-tools). For other clients see
[chapter 8](08-mcp-clients.md).

## Step 6: Ask your first question

Start a new conversation in Claude Code so that it loads the new server, and ask which projects it
can read. The AI calls the tool `polarion_list_projects`; most clients show the call and let you
open its result:

![A chat in which the user asks which Polarion projects the AI can read; the AI calls polarion_list_projects and answers with the projects](images/chat-list-projects.svg)

*Illustration: real tool call and result against a test server; the AI's wording varies.*

Now ask a real question about requirements. The AI reads in stages: first only the IDs, then only
the fields it needs. This keeps large projects within what the AI can take in at once.

![A chat in which the user asks which system requirements of PROJ-X are in draft; the AI calls polarion_list_requirement_ids with type sysReq and status draft and gets four IDs](images/chat-requirement-ids.svg)

*Illustration: real tool call and result against a test server; the AI's wording varies.*

![The AI calls polarion_get_requirements for three IDs with only the fields title and status](images/chat-get-requirements.svg)

*Illustration: real tool call and result against a test server; the AI's wording varies.*

**If you see something else:** "401 Token expired or invalid" means your token expired; replace it
with `polarion-mcp connection set-token POLARION`. "Tool blocked" means a permission blocks the
tool. All messages and what to do are in [chapter 10](10-troubleshooting.md).

## Where to go next

- Limit what the AI may do, per tool and per project: [chapter 6](06-tools-and-permissions.md).
- Add a second Polarion server or replace a token: [chapter 4](04-connections-and-tokens.md).
- See what was called: [chapter 9](09-activity-log.md).
- Use the server in Claude Desktop, Copilot CLI, VS Code or OpenCode: [chapter 8](08-mcp-clients.md).
