# Proposal

## Why

With a token that may not list projects, the view "Connections & tokens" hides which projects a connection already has, and "Add project" sits next to the field and is cut off at the right edge of a normal window. Users also cannot see which tools work with their token: write access stays "?" forever because nothing ever records it.

## What Changes

- The view "Connections & tokens" follows the AzDO MCP Manager: the connection list shows each connection's projects below it, with read and write marks.
- The connection data get a section "Projects (N)": a field for a project ID or project URL, the button "Add project" that is never cut off, a result line, and a table with ID, name, read, write, links and a remove button.
- A new column "What this token can do" shows three tiles "Read", "Write" and "Links" with a traffic light. A green tile has no details. A yellow or red tile filters the project table to the affected projects and shows the reason for each one.
- "Discover projects" lists all projects the token can see; it is disabled with an explanation when Polarion refuses the project list.
- Write and link rights per project are learned from real writes: success sets "yes", 403 sets "no". No test writes. A new token resets them to "?". "no" removes the write or link tools for that project.
- Removing a project from a connection, with confirmation.

## Capabilities

### New Capabilities

None.

### Modified Capabilities

- `connections`: "Named projects in the Manager" becomes the projects section, the project list in the connection list, removing projects and "Discover projects".
- `capability-detection`: "Effective rights per project" learns Write and Links from real writes instead of staying "?", and the Manager shows the rights as tiles with filter.

## Impact

- `PolarionMcp.Core`: project settings get a link right and the time of the last learned result; the writer reports the outcome of each write; connection service gets remove project.
- `PolarionMcp.Server`: `connection remove-project`; write outcome updates the stored rights, tool list changes are announced.
- `PolarionMcp.Manager.Core` / `PolarionMcp.Manager`: Connections view model and view rebuilt after `docs/konzept/ui-proposal/Connections.dc.html` (source: the design canvas, artboard "2 · Connections & tokens (projects + access)").
- Simulator: 403 on the project list (exists), 403 on write per project.
- Manual chapter on connections.
- No new NuGet packages.
