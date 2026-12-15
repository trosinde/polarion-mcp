# 2. Getting started

This chapter takes you once through the whole way: from the setup to the first answer about your
requirements in an AI client. It takes about ten minutes and needs no command line: everything is
done in the setup and in Polarion MCP Manager. Each step says what to do, why, and what you should
see. If you see something else, the step tells you where to look.

You need:

- Windows 10 or 11 and your normal user account (no admin rights);
- the address of your Polarion server, for example `https://polarion.example.local/polarion`;
- a Polarion account that can read at least one project;
- an AI client that supports MCP: Claude Code, Claude Desktop, GitHub Copilot (CLI or VS Code) or
  OpenCode.

The screenshots come from a test server that simulates Polarion. Your project names, IDs and numbers
will differ. If you prefer the command line, [chapter 4](04-connections-and-tokens.md) and
[chapter 5](05-projects-and-requirement-types.md) show the same steps as commands.

## Step 1: Install

Download `PolarionMcp-win-Setup.exe` from the
[newest release](https://github.com/trosinde/polarion-mcp/releases/latest) and start it with a
double-click. No admin prompt appears. The setup installs Polarion MCP for your Windows user and
starts Polarion MCP Manager, which opens on its Overview and stays in the notification area of the
taskbar ([chapter 3](03-installation.md) has the details).

![Overview of Polarion MCP Manager: server state, calls today, connections and MCP clients](images/manager-overview.png)

**If you see something else:** Windows shows "Windows protected your PC", or a company policy
blocks the program – [chapter 3](03-installation.md) describes what to do. If the Manager window
is closed, open it from the Start menu entry "Polarion MCP Manager" or from its icon in the
notification area.

## Step 2: Create a personal access token in Polarion

Polarion MCP reads Polarion with your rights, through the Polarion REST API. It identifies itself
with a personal access token instead of your password.

1. Open Polarion in the browser and go to your user account page.
2. Create a new personal access token. Give it an expiry date and write the date down.
3. Copy the token. Polarion shows it only once.

Keep the token in the clipboard for the next step. You will not need it again afterwards:
Polarion MCP stores it encrypted for your Windows user. When the token expires, you replace it
in the Manager ([chapter 4](04-connections-and-tokens.md#replace-an-expired-token)).

**If you see something else:** if your account page offers no personal access tokens, the
REST API or tokens are switched off on your server. Ask your Polarion administrator.

## Step 3: Add the connection

A connection is your Polarion server plus your token under a short name. `POLARION` is a good name
if you have only one server.

In the Manager, open "Connections & tokens". With no connection yet, the form for a new connection
is already open; otherwise choose "+ New connection".

1. **Short name:** keep `POLARION` or type your own; the AI uses it to pick the server.
2. **Server URL:** paste the address of your Polarion. Any address from the browser works: the
   server, `…/polarion`, or a project page.
3. **Project ID or Polarion address:** leave it empty. Fill it in only if your token may not list all
   projects (see below).
4. **Personal access token:** paste the token from step 2.
5. **Token valid until:** the expiry date, so the Manager reminds you before the token expires.
6. Choose **"Test and save"**.

Before it saves anything, the Manager tests the token and looks at what your server can do. The
connection then appears in the list, and "Connection test" shows what was detected:

![Page Connections & tokens: the connection POLARION with its projects and their read and write marks, the project table and the tiles What this token can do](images/manager-connections.png)

What the test tells you:

- **Token status** in the list: valid, and how long until it expires.
- **Detected** features: what the AI can use on this server. A "no" removes the matching tool or
  option. "change history" is not offered yet because the Polarion REST API has no history endpoint.

**If you see something else:** "401 Token expired or invalid" means Polarion refused the token;
nothing was saved, so paste a fresh token and save again. "403 The token may not list projects"
means your token may read projects but not list them: enter the project ID (for example `PROJ-X`)
or a project page address in "Project ID or project URL" and save again. "Server unreachable" or
"Polarion REST API not available on this server" point to the address or the network – see
[chapter 10](10-troubleshooting.md#the-command-line-says). Everything about connections and tokens
is in [chapter 4](04-connections-and-tokens.md).

## Step 4: Check your projects and what counts as a requirement

Polarion stores requirements, test cases, change requests and more as work items. The AI should get
your requirements only, so Polarion MCP keeps per project a list of requirement types. It proposed
them during the test; check them now.

Open "Projects & fields". The list on the left shows the projects your token can read; checked
projects are visible to the AI. Select a project you know: "Requirement types" lists its work item
types, and the checked ones count as requirements.

![Page Projects & fields: the projects visible to the AI and the requirement types of PROJ-X, with the requirement types checked](images/manager-projects.png)

Uncheck projects the AI should not see. If a requirement type is missing or a test case is checked,
change the boxes and choose "Save requirement types"; "Choose automatically" brings back the
proposal.

**If you see something else:** if no type is checked, the project returns no requirements to the
AI – check the types your team uses for requirements. If the list of projects is empty, the
connection test did not run or found no readable project; go back to step 3.
[Chapter 5](05-projects-and-requirement-types.md) explains projects and requirement types in depth.

## Step 5: Connect your AI client

The AI client starts Polarion MCP itself whenever it needs it. You only register the program once.

Open "MCP clients". There is one card per tool: Claude, GitHub Copilot and OpenCode, each with a
switch between the command-line and the desktop variant. On the side of your client:

- **Claude Code:** "Run" registers the server with the `claude` command line.
- **Claude Desktop, Copilot CLI, VS Code, OpenCode:** "Write to config" (for VS Code "User
  mcp.json") adds the server to the client's configuration file and keeps a backup.

Or choose "Copy prompt", paste it into your assistant, and it sets up the server itself.

![Page MCP clients with the program path and one card per tool with its setup status](images/manager-clients.png)

The side then shows "set up". Restart the client so that it loads the server. The client
configuration contains only the path to the program, never your token.

**If you see something else:** "Claude Code CLI (“claude”) not found" means the `claude` command
is not on the search path: use "Copy command" and run it in a terminal where `claude` works.
"File faulty" means the client's file is not valid JSON; the Manager left it unchanged – see
[chapter 10](10-troubleshooting.md#the-managers-mcp-clients-page-says). All clients and buttons
are described in [chapter 8](08-mcp-clients.md).

## Step 6: Ask your first question

Start a new conversation in your AI client so that it loads the new server, and ask which projects
it can read, for example "Which Polarion projects do you know?". The AI calls the tool `polarion_list_projects`; most clients show the call and let you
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
in "Connections & tokens" with "Replace token". "Tool blocked" means a permission blocks the
tool. All messages and what to do are in [chapter 10](10-troubleshooting.md).

## Where to go next

- Limit what the AI may do, per tool and per project: [chapter 6](06-tools-and-permissions.md).
- Add a second Polarion server or replace a token: [chapter 4](04-connections-and-tokens.md).
- See what was called: [chapter 9](09-activity-log.md).
- Use the server in another client: [chapter 8](08-mcp-clients.md).
- Work on the command line: [chapter 4](04-connections-and-tokens.md) and
  [chapter 5](05-projects-and-requirement-types.md).
