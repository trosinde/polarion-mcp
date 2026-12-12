# Design

## Context

- The detection started with `GET /projects?page[size]=1`. A 403 there was mapped to "403 No access"
  and the connection was not saved, although the same token could read `GET /projects/{id}`.
- `PolarionClient` builds `<url>/rest/v1`; a URL without the context path `/polarion` answered with
  an HTML 404, which the detection reports as "Polarion REST API not available on this server".

## Goals / Non-Goals

**Goals:**
- Any URL copied from the browser works.
- A token that may not list projects works with the projects the user names, several per connection.
- Only tools that work are offered; ping stays meaningful.

**Non-Goals:**
- Guessing project IDs or searching for projects without listing rights.
- A different connection per project.

## Decisions

### D1 Normalize on the path, not on a fixed suffix

`ConnectionRules.NormalizeUrl` trims, requires HTTPS, rejects user info, drops query and fragment,
cuts the path after the first `polarion` segment (or before a `rest` segment) and adds `/polarion`
to an empty path. A path without either segment is kept, so a custom context path such as
`/custom/polarion` or a reverse-proxy path still works.

### D2 Named projects as fallback, decided by the detector

On 403 for the project list the detector reads every project already in the connection
(`GET /projects/{id}`). Readable ones become the project list, the result gets
`ProjectListScope = "explicit"`, and the feature checks run as usual on the first readable project.
No named project gives the guiding 403 message; none readable gives "403 No access to project(s) …".
401 stays "401 Token expired or invalid". Because the decision is in the detector, the background
detection at server start keeps working for such connections without extra state.

### D3 Projects named on the connection

`--project` and a project in the pasted URL seed `Connection.Projects` before the first test.
`add-project` adds one project with read "unknown", runs the test, and removes the project again
when the token cannot read it, so no dead entries remain. All projects of one server share the
connection and its token.

### D4 Ping

In explicit mode `polarion_ping` reads `/projects/{first readable}` instead of the project list, so
it reports "OK" instead of a false 403.

## Risks / Trade-offs

- A named project that loses read rights is marked read "no" like before; the user can remove or
  re-add it.
- The page size cannot be measured without the project list; the default of 100 is kept.
